using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Serialization;
using MuServer.Protocol;

namespace MuServer.JoinServer;

internal sealed class JoinCaptureDocument
{
    public string Schema { get; init; } = "mu-joinserver-capture/v1";

    public string Source { get; init; } = "synthetic-rewrite-test";

    public DateTime StartedUtc { get; init; } = DateTime.UtcNow;

    public DateTime? FinishedUtc { get; set; }

    public string State { get; set; } = "recording";

    public List<JoinCaptureEvent> Events { get; init; } = [];
}

internal sealed record JoinCaptureEvent
{
    public long Sequence { get; init; }

    public long ConnectionSequence { get; init; }

    public DateTime CapturedUtc { get; init; }

    public int ConnectionId { get; init; }

    public string Endpoint { get; init; } = string.Empty;

    public string Transport { get; init; } = "tcp";

    public string Direction { get; init; } = string.Empty;

    public string EventType { get; init; } = "wire";

    public string Header { get; init; } = string.Empty;

    public int HeaderSize { get; init; }

    public int DeclaredSize { get; init; }

    public int ActualSize { get; init; }

    public string HeadCode { get; init; } = string.Empty;

    public string RawHex { get; init; } = string.Empty;

    public string? Parser { get; init; }

    public string? Handler { get; init; }

    public string? Result { get; init; }

    public string? Error { get; init; }

    public string? Account { get; init; }

    public ushort? ServerCode { get; init; }

    public long? SessionGeneration { get; init; }

    public string? Target { get; init; }
}

internal sealed record JoinCapturePacket(
    string Header,
    int HeaderSize,
    int DeclaredSize,
    int ActualSize,
    byte HeadCode,
    string RawHex,
    bool IsEncrypted,
    bool LengthMatches,
    string? Account,
    ushort? ServerCode,
    IReadOnlyList<JoinCaptureUnknownRange> UnknownRanges,
    string Classification);

internal sealed record JoinCaptureUnknownRange(int Offset, int Length, string Hex);

internal sealed record JoinCaptureMatrixRow(
    string Direction,
    string Transport,
    string HeadCode,
    ushort? ServerCode,
    string Account,
    int Count,
    IReadOnlyList<int> Lengths,
    IReadOnlyList<string> Headers,
    IReadOnlyList<long> SampleSequences);

internal sealed class JoinCaptureAnalysis
{
    public string Schema { get; init; } = "mu-joinserver-capture-analysis/v1";

    public string Source { get; init; } = string.Empty;

    public List<JoinCapturePacketAnalysis> Packets { get; init; } = [];

    public List<JoinCaptureMatrixRow> Matrix { get; init; } = [];
}

internal sealed record JoinCapturePacketAnalysis(
    long Sequence,
    string Direction,
    string Transport,
    JoinCapturePacket Packet);

internal sealed class JoinCaptureDiff
{
    public string Schema { get; init; } = "mu-joinserver-capture-diff/v1";

    public string LeftSource { get; init; } = string.Empty;

    public string RightSource { get; init; } = string.Empty;

    public List<JoinCaptureEventDiff> Events { get; init; } = [];
}

internal sealed record JoinCaptureEventDiff(
    int Index,
    long? LeftSequence,
    long? RightSequence,
    string? Difference,
    IReadOnlyList<int> ByteOffsets,
    IReadOnlyList<string> MetadataDifferences,
    string? LeftHex,
    string? RightHex);

internal sealed record JoinReplayResult(
    string Schema,
    string Source,
    int FrameCount,
    int EncryptedFrameCount,
    int InvalidEventCount,
    IReadOnlyList<JoinReplayFrame> Frames,
    IReadOnlyList<string> Errors);

internal sealed record JoinReplayFrame(
    long Sequence,
    int ConnectionId,
    long ConnectionSequence,
    int Length,
    string Header,
    byte HeadCode,
    bool IsEncrypted);

internal sealed class JoinCaptureRecorder : IDisposable
{
    private readonly object _sync = new();
    private readonly string _outputPath;
    private readonly JoinCaptureDocument _document;
    private readonly Dictionary<int, long> _connectionSequences = [];
    private long _sequence;
    private bool _disposed;

    /// <summary>Minimum wall-clock distance between two full-document rewrites.</summary>
    private static readonly TimeSpan SaveInterval = TimeSpan.FromSeconds(2);

    /// <summary>
    /// JS26-09 (缺口总账 2026-10-26 §三): the recorder used to keep an UNBOUNDED
    /// List&lt;JoinCaptureEvent&gt; — the §12.3 P3 round fixed only the I/O half
    /// (the save debounce), not the growth half, so <c>RecordPackets=1</c> on a
    /// long-running box allocated until the process died. The document keeps the
    /// NEWEST <see cref="MaxEvents"/> events: once the cap is hit, the oldest
    /// quarter is dropped in one amortised cut and the sequence numbers stay
    /// monotonic, so the offline tools (analyze / diff / replay) keep working on
    /// the retained window.
    /// </summary>
    public const int MaxEvents = 100_000;

    private readonly int _maxEvents;
    private readonly int _trimBatch;

    private DateTime _lastFlushUtc = DateTime.MinValue;

    public JoinCaptureRecorder(string outputPath, string source = "synthetic-rewrite-test", int maxEvents = MaxEvents)
    {
        _outputPath = Path.GetFullPath(outputPath);
        _document = new JoinCaptureDocument { Source = source };
        // The bench injects a tiny cap; production keeps the 100k default.
        _maxEvents = Math.Max(4, maxEvents);
        _trimBatch = Math.Max(1, _maxEvents / 4);
        SaveLocked();
    }

    public void RecordFrame(
        int connectionId,
        string endpoint,
        string direction,
        ReadOnlySpan<byte> raw,
        string? parser = null,
        string? handler = null,
        string? result = null,
        string? account = null,
        ushort? serverCode = null,
        long? sessionGeneration = null,
        string? error = null)
    {
        byte[] copy = raw.ToArray();
        MuPacketMetadata metadata = ReadMetadata(copy);
        Record(new JoinCaptureEvent
        {
            ConnectionId = connectionId,
            Endpoint = endpoint,
            Direction = direction,
            EventType = "wire",
            Header = metadata.Header,
            HeaderSize = metadata.HeaderSize,
            DeclaredSize = metadata.DeclaredSize,
            ActualSize = copy.Length,
            HeadCode = metadata.HeadCode,
            RawHex = Convert.ToHexString(copy),
            Parser = parser,
            Handler = handler,
            Result = result,
            Account = account,
            ServerCode = serverCode,
            SessionGeneration = sessionGeneration,
            Error = error,
        });
    }

    public void RecordUdp(
        string endpoint,
        string direction,
        ReadOnlySpan<byte> payload,
        string? result = null,
        string? error = null)
    {
        byte[] copy = payload.ToArray();
        Record(new JoinCaptureEvent
        {
            ConnectionId = -1,
            Endpoint = endpoint,
            Transport = "udp",
            Direction = direction,
            EventType = "datagram",
            Header = copy.Length == 0 ? string.Empty : $"0x{copy[0]:X2}",
            HeaderSize = 0,
            DeclaredSize = copy.Length,
            ActualSize = copy.Length,
            HeadCode = string.Empty,
            RawHex = Convert.ToHexString(copy),
            Result = result,
            Error = error,
            Target = endpoint,
        });
    }

    public void RecordError(
        int connectionId,
        string endpoint,
        string direction,
        string error)
    {
        Record(new JoinCaptureEvent
        {
            ConnectionId = connectionId,
            Endpoint = endpoint,
            Direction = direction,
            EventType = "error",
            Error = error,
        });
    }

    private void Record(JoinCaptureEvent captureEvent)
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            long connectionSequence = captureEvent.ConnectionId < 0
                ? 0
                : _connectionSequences.TryGetValue(captureEvent.ConnectionId, out long previous)
                    ? previous + 1
                    : 1;
            if (captureEvent.ConnectionId >= 0)
            {
                _connectionSequences[captureEvent.ConnectionId] = connectionSequence;
            }

            JoinCaptureEvent completed = captureEvent with
            {
                Sequence = ++_sequence,
                ConnectionSequence = connectionSequence,
                CapturedUtc = DateTime.UtcNow,
            };
            _document.Events.Add(completed);
            if (_document.Events.Count >= _maxEvents)
            {
                // JS26-09: drop the oldest quarter in one cut — removing one event
                // at a time would be O(N) per packet on a saturated recorder.
                _document.Events.RemoveRange(0, _trimBatch);
            }

            // Report §12.3 P3: SaveLocked rewrites the whole JSON document, so
            // flushing on every frame is O(N²) I/O — with RecordPackets=1 left on
            // in production that thrashes the disk once per packet. Coalesce: at
            // most one rewrite per <see cref="SaveInterval"/> while recording; the
            // final state is always flushed by <see cref="Dispose"/>.
            if (DateTime.UtcNow - _lastFlushUtc >= SaveInterval)
            {
                SaveLocked();
            }
        }
    }

    private void SaveLocked()
    {
        string? directory = Path.GetDirectoryName(_outputPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string temporaryPath = _outputPath + ".tmp";
        string json = JsonSerializer.Serialize(_document, JoinCaptureJson.Options);
        File.WriteAllText(temporaryPath, json, JoinCaptureJson.Utf8NoBom);
        File.Move(temporaryPath, _outputPath, overwrite: true);
        _lastFlushUtc = DateTime.UtcNow;
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _document.State = "completed";
            _document.FinishedUtc = DateTime.UtcNow;
            SaveLocked();
            _disposed = true;
        }
    }

    internal static MuPacketMetadata ReadMetadata(ReadOnlySpan<byte> raw)
    {
        if (raw.IsEmpty)
        {
            return new MuPacketMetadata(string.Empty, 0, 0, string.Empty, false, false);
        }

        byte header = raw[0];
        bool shortHeader = header is 0xC1 or 0xC3;
        bool recognized = header is 0xC1 or 0xC2 or 0xC3 or 0xC4;
        int headerSize = recognized ? shortHeader ? 3 : 4 : 0;
        int declaredSize = header switch
        {
            0xC1 or 0xC3 when raw.Length >= 2 => raw[1],
            0xC2 or 0xC4 when raw.Length >= 3 => BinaryPrimitives.ReadUInt16BigEndian(raw.Slice(1, 2)),
            _ => raw.Length,
        };
        byte head = headerSize > 0 && raw.Length >= headerSize ? raw[headerSize - 1] : (byte)0;
        bool lengthMatches = recognized &&
            raw.Length >= headerSize &&
            ((shortHeader && raw.Length >= 2) || (!shortHeader && raw.Length >= 3)) &&
            declaredSize >= headerSize &&
            declaredSize == raw.Length;
        return new MuPacketMetadata(
            $"0x{header:X2}",
            headerSize,
            declaredSize,
            headerSize > 0 && raw.Length >= headerSize ? $"0x{head:X2}" : string.Empty,
            header is 0xC3 or 0xC4,
            lengthMatches);
    }
}

internal readonly record struct MuPacketMetadata(
    string Header,
    int HeaderSize,
    int DeclaredSize,
    string HeadCode,
    bool IsEncrypted,
    bool LengthMatches);

internal static class JoinCaptureJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static readonly System.Text.Encoding Utf8NoBom = new System.Text.UTF8Encoding(false);
}

internal static class JoinCaptureAnalysisEngine
{
    public static JoinCaptureDocument Load(string path)
    {
        JoinCaptureDocument document = JsonSerializer.Deserialize<JoinCaptureDocument>(
            File.ReadAllText(path),
            JoinCaptureJson.Options)
            ?? throw new InvalidDataException("Capture document is empty or invalid.");
        if (!string.Equals(document.Schema, "mu-joinserver-capture/v1", StringComparison.Ordinal))
        {
            throw new InvalidDataException($"Unsupported capture schema '{document.Schema}'.");
        }

        if (document.Events is null)
        {
            throw new InvalidDataException("Capture document events are missing.");
        }

        return document;
    }

    public static JoinCaptureAnalysis Analyze(JoinCaptureDocument document)
    {
        var analysis = new JoinCaptureAnalysis { Source = document.Source };
        var matrix = new Dictionary<(string Direction, string Transport, string Head, ushort? Server, string Account), MatrixAccumulator>();
        foreach (JoinCaptureEvent? captureEvent in document.Events ?? [])
        {
            if (captureEvent is null)
            {
                analysis.Packets.Add(new JoinCapturePacketAnalysis(
                    0,
                    string.Empty,
                    string.Empty,
                    InvalidPacket(string.Empty, "null-event")));
                continue;
            }

            if (!string.Equals(captureEvent.EventType, "wire", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(captureEvent.RawHex))
            {
                analysis.Packets.Add(new JoinCapturePacketAnalysis(
                    captureEvent.Sequence,
                    captureEvent.Direction,
                    captureEvent.Transport,
                    InvalidPacket(captureEvent.RawHex ?? string.Empty, "missing-raw-hex")));
                continue;
            }

            byte[] raw;
            try
            {
                raw = Convert.FromHexString(captureEvent.RawHex);
            }
            catch (FormatException)
            {
                analysis.Packets.Add(new JoinCapturePacketAnalysis(
                    captureEvent.Sequence,
                    captureEvent.Direction,
                    captureEvent.Transport,
                    InvalidPacket(captureEvent.RawHex, "invalid-hex")));
                continue;
            }

            JoinCapturePacket packet = AnalyzePacket(raw);
            analysis.Packets.Add(new JoinCapturePacketAnalysis(
                captureEvent.Sequence,
                captureEvent.Direction,
                captureEvent.Transport,
                packet));
            string account = packet.Account ?? string.Empty;
            var key = (captureEvent.Direction, captureEvent.Transport, packet.HeadCode.ToString("X2"), packet.ServerCode, account);
            if (!matrix.TryGetValue(key, out MatrixAccumulator? accumulator))
            {
                accumulator = new MatrixAccumulator();
                matrix[key] = accumulator;
            }

            accumulator.Count++;
            accumulator.Lengths.Add(packet.ActualSize);
            accumulator.Headers.Add(packet.Header);
            accumulator.Sequences.Add(captureEvent.Sequence);
        }

        foreach (KeyValuePair<(string Direction, string Transport, string Head, ushort? Server, string Account), MatrixAccumulator> pair in matrix)
        {
            analysis.Matrix.Add(new JoinCaptureMatrixRow(
                pair.Key.Direction,
                pair.Key.Transport,
                $"0x{pair.Key.Head}",
                pair.Key.Server,
                pair.Key.Account,
                pair.Value.Count,
                pair.Value.Lengths.Order().ToArray(),
                pair.Value.Headers.Order(StringComparer.Ordinal).Distinct(StringComparer.Ordinal).ToArray(),
                pair.Value.Sequences.ToArray()));
        }

        return analysis;
    }

    private static JoinCapturePacket InvalidPacket(string rawHex, string classification) =>
        new(
            string.Empty,
            0,
            0,
            0,
            0,
            rawHex,
            false,
            false,
            null,
            null,
            [],
            classification);

    public static JoinCapturePacket AnalyzePacket(ReadOnlySpan<byte> raw)
    {
        MuPacketMetadata metadata = JoinCaptureRecorder.ReadMetadata(raw);
        byte? head = metadata.HeadCode.Length == 4 ? Convert.ToByte(metadata.HeadCode[2..], 16) : null;
        ushort? serverCode = null;
        string? account = null;
        List<JoinCaptureUnknownRange> unknown = [];
        string classification = "generic";
        if (head is 0x40 or 0x10)
        {
            classification = metadata.IsEncrypted
                ? "encrypted-wire"
                : head == 0x40 ? "restore-inbound" : "allow-connection-inbound";
            int serverOffset = metadata.HeaderSize + 1;
            int accountOffset = serverOffset + 2;
            if (!metadata.IsEncrypted && raw.Length >= accountOffset + 2)
            {
                serverCode = BinaryPrimitives.ReadUInt16LittleEndian(raw.Slice(serverOffset, 2));
            }

            if (!metadata.IsEncrypted && raw.Length >= accountOffset + JoinProtocol.AccountLength)
            {
                account = JoinProtocol.ReadFixedString(raw.Slice(accountOffset, JoinProtocol.AccountLength));
            }

            int knownEnd = !metadata.IsEncrypted && raw.Length >= accountOffset + JoinProtocol.AccountLength
                ? accountOffset + JoinProtocol.AccountLength
                : Math.Min(raw.Length, accountOffset);
            if (raw.Length > knownEnd)
            {
                unknown.Add(new JoinCaptureUnknownRange(knownEnd, raw.Length - knownEnd, Convert.ToHexString(raw[knownEnd..])));
            }
        }

        return new JoinCapturePacket(
            metadata.Header,
            metadata.HeaderSize,
            metadata.DeclaredSize,
            raw.Length,
            head ?? 0,
            Convert.ToHexString(raw),
            metadata.IsEncrypted,
            metadata.LengthMatches,
            account,
            serverCode,
            unknown,
            classification);
    }

    private sealed class MatrixAccumulator
    {
        public int Count;
        public List<int> Lengths { get; } = [];
        public List<string> Headers { get; } = [];
        public List<long> Sequences { get; } = [];
    }
}

internal static class JoinCaptureDiffEngine
{
    public static JoinCaptureDiff Diff(JoinCaptureDocument left, JoinCaptureDocument right)
    {
        if (left.Events is null || right.Events is null)
        {
            throw new InvalidDataException("Capture document events are missing.");
        }

        var diff = new JoinCaptureDiff { LeftSource = left.Source, RightSource = right.Source };
        int count = Math.Max(left.Events.Count, right.Events.Count);
        for (int index = 0; index < count; index++)
        {
            JoinCaptureEvent? leftEvent = index < left.Events.Count ? left.Events[index] : null;
            JoinCaptureEvent? rightEvent = index < right.Events.Count ? right.Events[index] : null;
            List<int> offsets = ByteDiff(leftEvent?.RawHex, rightEvent?.RawHex, out bool invalidRawHex);
            List<string> metadataDifferences = leftEvent is null || rightEvent is null
                ? []
                : MetadataDifferences(leftEvent, rightEvent);
            string? difference = leftEvent is null ? "right-only" : rightEvent is null ? "left-only" :
                invalidRawHex ? "invalid-hex" :
                offsets.Count > 0 ? "raw-bytes" :
                metadataDifferences.Count > 0 ? "event-metadata" : null;
            if (difference is not null)
            {
                diff.Events.Add(new JoinCaptureEventDiff(
                    index,
                    leftEvent?.Sequence,
                    rightEvent?.Sequence,
                    difference,
                    offsets,
                    metadataDifferences,
                    leftEvent?.RawHex,
                    rightEvent?.RawHex));
            }
        }

        return diff;
    }

    private static List<string> MetadataDifferences(JoinCaptureEvent left, JoinCaptureEvent right)
    {
        var differences = new List<string>();
        AddIfDifferent(differences, "endpoint", left.Endpoint, right.Endpoint);
        AddIfDifferent(differences, "transport", left.Transport, right.Transport);
        AddIfDifferent(differences, "direction", left.Direction, right.Direction);
        AddIfDifferent(differences, "eventType", left.EventType, right.EventType);
        AddIfDifferent(differences, "connectionId", left.ConnectionId.ToString(), right.ConnectionId.ToString());
        AddIfDifferent(differences, "connectionSequence", left.ConnectionSequence.ToString(), right.ConnectionSequence.ToString());
        AddIfDifferent(differences, "header", left.Header, right.Header);
        AddIfDifferent(differences, "headCode", left.HeadCode, right.HeadCode);
        AddIfDifferent(differences, "parser", left.Parser, right.Parser);
        AddIfDifferent(differences, "handler", left.Handler, right.Handler);
        AddIfDifferent(differences, "result", left.Result, right.Result);
        AddIfDifferent(differences, "error", left.Error, right.Error);
        AddIfDifferent(differences, "account", left.Account, right.Account);
        AddIfDifferent(differences, "target", left.Target, right.Target);
        if (left.HeaderSize != right.HeaderSize) differences.Add("headerSize");
        if (left.DeclaredSize != right.DeclaredSize) differences.Add("declaredSize");
        if (left.ActualSize != right.ActualSize) differences.Add("actualSize");
        if (left.ServerCode != right.ServerCode) differences.Add("serverCode");
        if (left.SessionGeneration != right.SessionGeneration) differences.Add("sessionGeneration");
        return differences;
    }

    private static void AddIfDifferent(List<string> differences, string name, string? left, string? right)
    {
        if (!string.Equals(left, right, StringComparison.Ordinal))
        {
            differences.Add(name);
        }
    }

    private static List<int> ByteDiff(string? leftHex, string? rightHex, out bool invalidRawHex)
    {
        invalidRawHex = false;
        if (leftHex is null || rightHex is null)
        {
            invalidRawHex = leftHex is not null || rightHex is not null;
            return [];
        }

        byte[] left;
        byte[] right;
        try
        {
            left = Convert.FromHexString(leftHex);
            right = Convert.FromHexString(rightHex);
        }
        catch (FormatException)
        {
            invalidRawHex = true;
            return [];
        }

        int count = Math.Max(left.Length, right.Length);
        var offsets = new List<int>();
        for (int index = 0; index < count; index++)
        {
            byte leftByte = index < left.Length ? left[index] : (byte)0;
            byte rightByte = index < right.Length ? right[index] : (byte)0;
            if (index >= left.Length || index >= right.Length || leftByte != rightByte)
            {
                offsets.Add(index);
            }
        }

        return offsets;
    }
}

internal static class JoinCaptureReplayEngine
{
    public static JoinReplayResult Replay(JoinCaptureDocument document)
    {
        var frames = new List<JoinReplayFrame>();
        var errors = new List<string>();
        var decoders = new Dictionary<int, MuPacketStreamDecoder>();
        var invalidConnections = new HashSet<int>();
        int invalidEvents = 0;
        int encrypted = 0;
        foreach (JoinCaptureEvent? captureEvent in document.Events ?? [])
        {
            if (captureEvent is null)
            {
                invalidEvents++;
                errors.Add("null capture event");
                continue;
            }

            if (!string.Equals(captureEvent.EventType, "wire", StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(captureEvent.Direction, "inbound", StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(captureEvent.Transport, "tcp", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (captureEvent.ConnectionId < 0)
            {
                invalidEvents++;
                errors.Add($"sequence {captureEvent.Sequence}: inbound TCP event has no connection id");
                continue;
            }

            if (invalidConnections.Contains(captureEvent.ConnectionId))
            {
                continue;
            }

            try
            {
                if (string.IsNullOrWhiteSpace(captureEvent.RawHex))
                {
                    throw new InvalidDataException("wire event has no bytes");
                }

                byte[] raw = Convert.FromHexString(captureEvent.RawHex);
                if (raw.Length == 0)
                {
                    throw new InvalidDataException("wire event has no bytes");
                }

                if (!decoders.TryGetValue(captureEvent.ConnectionId, out MuPacketStreamDecoder? decoder))
                {
                    decoder = new MuPacketStreamDecoder();
                    decoders[captureEvent.ConnectionId] = decoder;
                }

                decoder.Append(raw);
                while (decoder.TryRead(out MuPacketFrame? frame) && frame is not null)
                {
                    if (frame.IsEncrypted)
                    {
                        encrypted++;
                    }

                    frames.Add(new JoinReplayFrame(
                        captureEvent.Sequence,
                        captureEvent.ConnectionId,
                        captureEvent.ConnectionSequence,
                        frame.Size,
                        $"0x{(byte)frame.Header:X2}",
                        frame.HeadCode,
                        frame.IsEncrypted));
                }
            }
            catch (Exception exception) when (exception is InvalidDataException or FormatException)
            {
                invalidEvents++;
                invalidConnections.Add(captureEvent.ConnectionId);
                errors.Add($"sequence {captureEvent.Sequence}: {exception.Message}");
            }
        }

        foreach (KeyValuePair<int, MuPacketStreamDecoder> pair in decoders)
        {
            if (invalidConnections.Contains(pair.Key) || pair.Value.BufferedBytes == 0)
            {
                continue;
            }

            invalidEvents++;
            errors.Add($"connection {pair.Key}: stream ended with {pair.Value.BufferedBytes} buffered byte(s)");
        }

        return new JoinReplayResult(
            "mu-joinserver-replay/v1",
            document.Source,
            frames.Count,
            encrypted,
            invalidEvents,
            frames,
            errors);
    }
}

internal static class JoinCaptureFile
{
    public static void Write<T>(string path, T value)
    {
        string fullPath = Path.GetFullPath(path);
        string? directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string temporaryPath = fullPath + ".tmp";
        File.WriteAllText(temporaryPath, JsonSerializer.Serialize(value, JoinCaptureJson.Options), JoinCaptureJson.Utf8NoBom);
        File.Move(temporaryPath, fullPath, overwrite: true);
    }
}
