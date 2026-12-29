using System.Buffers.Binary;

namespace MuServer.GameServer;

internal static partial class IntegrationSelfTest
{
    // Literal native offsets from sub_14020A020 and sub_140266460. None of these
    // expected frames is built by the production response builders under test.
    private static async Task CheckExds35ConsumersAsync(GameServerHost host, FakeClient client,
        FakeExDataServerCapture ex, ushort index, CancellationToken ct)
    {
        byte[] Reply(int size, byte head, byte sub)
        {
            var frame = new byte[size]; frame[0] = 0xC1; frame[1] = (byte)size;
            frame[2] = head; frame[3] = sub;
            BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(4), index);
            return frame;
        }
        // XSV-44 negative: the requester leg carries the approver's own name at [30];
        // a mismatch must be rejected before any matching state is touched.
        byte[] foreignApproval = Reply(44, 0xA4, 5);
        BinaryPrimitives.WriteInt32LittleEndian(foreignApproval.AsSpan(4), -3);
        BinaryPrimitives.WriteUInt32LittleEndian(foreignApproval.AsSpan(8), index);
        GameProtocol.WriteFixedString(foreignApproval.AsSpan(19, 10), "Applicant");
        GameProtocol.WriteFixedString(foreignApproval.AsSpan(30, 10), "Stranger");
        await ex.SendAsync(foreignApproval, ct);
        await WaitUntilAsync(() => host.ExOuterIdentityRejected >= 1, ct);

        byte[] approval = Reply(44, 0xA4, 5);
        BinaryPrimitives.WriteInt32LittleEndian(approval.AsSpan(4), -3);
        BinaryPrimitives.WriteUInt32LittleEndian(approval.AsSpan(8), index);
        GameProtocol.WriteFixedString(approval.AsSpan(19, 10), "Applicant");
        GameProtocol.WriteFixedString(approval.AsSpan(30, 10), "Hero");
        approval[16] = 1;
        await ex.SendAsync(approval, ct);
        byte[] approved = await ReadFrameAsync(client.Stream, 24, ct);
        Assert(approved[2] == 0xEF && approved[3] == 5 && approved[15] == 1
            && GameProtocol.ReadFixedString(approved.AsSpan(4, 10)) == "Applicant"
            && BinaryPrimitives.ReadInt32LittleEndian(approved.AsSpan(20)) == -3,
            "E-2 approval produces native 24B EF/05 and preserves signed result");

        var matchingField = typeof(GameServerHost).GetField("_exPartyMatching",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        var matchingStates = (System.Collections.Concurrent.ConcurrentDictionary<int, GameServerHost.ExPartyMatching>)
            matchingField.GetValue(host)!;
        var matchingState = matchingStates[index];
        lock (matchingState)
        {
            matchingState.Registered = true;
            matchingState.InQueue = true;
        }
        byte[] peerApproval = Reply(44, 0xA4, 5);
        BinaryPrimitives.WriteInt32LittleEndian(peerApproval.AsSpan(4), -7);
        BinaryPrimitives.WriteUInt32LittleEndian(peerApproval.AsSpan(12), index);
        GameProtocol.WriteFixedString(peerApproval.AsSpan(19, 10), "Hero");
        peerApproval[16] = 1;
        peerApproval[17] = 1;
        peerApproval[18] = 2;
        await ex.SendAsync(peerApproval, ct);
        byte[] peerApproved = await ReadFrameAsync(client.Stream, 24, ct);
        Assert(peerApproved[2] == 0xEF && peerApproved[3] == 5,
            "XSV-45 peer approval routes EF/05 when [18] is 2");
        lock (matchingState)
            Assert(matchingState.Registered && matchingState.InQueue,
                "XSV-45 [16]!=0 preserves Registered and InQueue");

        peerApproval[16] = 0;
        peerApproval[18] = 0;
        await ex.SendAsync(peerApproval, ct);
        byte[] peerApprovedZero = await ReadFrameAsync(client.Stream, 24, ct);
        Assert(peerApprovedZero[2] == 0xEF && peerApprovedZero[3] == 5,
            "XSV-45 peer approval still routes EF/05 when [18] is 0");
        lock (matchingState)
            Assert(!matchingState.Registered && matchingState.InQueue,
                "XSV-45 peer denial clears Registered only when [16]==0");

        byte[] snapshot = new byte[216]; snapshot[0] = 0xC2; snapshot[2] = 216;
        snapshot[3] = 0xA4; snapshot[4] = 0x11;
        BinaryPrimitives.WriteInt32LittleEndian(snapshot.AsSpan(8), 1);
        BinaryPrimitives.WriteInt32LittleEndian(snapshot.AsSpan(24), 0x10203040);
        BinaryPrimitives.WriteUInt32LittleEndian(snapshot.AsSpan(28), index);
        snapshot[36] = 1;
        GameProtocol.WriteFixedString(snapshot.AsSpan(44, 10), "Hero");
        await ex.SendAsync(snapshot, ct);
        await WaitUntilAsync(() => host.GetExPartySnapshot(host.ResolveSessionForLinkTest(index)!) is { Length: 216 },
            ct);

        // XSV-44 negative: a snapshot whose member table does not contain this session is rejected
        // and the previously accepted snapshot survives.
        ClientSession partySession = host.ResolveSessionForLinkTest(index)!;
        byte[] acceptedSnapshot = host.GetExPartySnapshot(partySession)!;
        byte[] foreignSnapshot = new byte[216]; foreignSnapshot[0] = 0xC2; foreignSnapshot[2] = 216;
        foreignSnapshot[3] = 0xA4; foreignSnapshot[4] = 0x11;
        BinaryPrimitives.WriteInt32LittleEndian(foreignSnapshot.AsSpan(8), 1);
        BinaryPrimitives.WriteInt32LittleEndian(foreignSnapshot.AsSpan(24), 0x55667788);
        BinaryPrimitives.WriteUInt32LittleEndian(foreignSnapshot.AsSpan(28), index);
        foreignSnapshot[36] = 1;
        GameProtocol.WriteFixedString(foreignSnapshot.AsSpan(44, 10), "Stranger");
        await ex.SendAsync(foreignSnapshot, ct);
        await WaitUntilAsync(() => host.ExOuterIdentityRejected >= 2, ct);
        Assert(host.GetExPartySnapshot(partySession)!.AsSpan().SequenceEqual(acceptedSnapshot),
            "0xA4/11 for a non-member is rejected and the prior snapshot survives (XSV-44)");

        // XSV-44 negative: a sync answering a different party serial is rejected.
        byte[] foreignSync = Reply(148, 0xA4, 0x12);
        BinaryPrimitives.WriteInt32LittleEndian(foreignSync.AsSpan(8), 0x55667788);
        await ex.SendAsync(foreignSync, ct);
        await WaitUntilAsync(() => host.ExOuterIdentityRejected >= 3, ct);

        byte[] sync = Reply(148, 0xA4, 0x12);
        BinaryPrimitives.WriteInt32LittleEndian(sync.AsSpan(8), 0x10203040);
        for (int i = 12; i < 146; i++) sync[i] = (byte)(i ^ 0xA5);
        await ex.SendAsync(sync, ct);
        byte[] synchronized = await ReadFrameAsync(client.Stream, 137, ct);
        Assert(synchronized[0] == 0xC1 && synchronized[1] == 137 && synchronized[2] == 0
            && synchronized.AsSpan(3, 10).SequenceEqual(sync.AsSpan(136, 10))
            && synchronized.AsSpan(13, 124).SequenceEqual(sync.AsSpan(12, 124)),
            "E-4 sync produces native 137B client frame with tail/name rearranged");

        // XSV-50 consumer half: the 20B A4/14 becomes the native 16B C1 10 EF 10
        // (type@4 + 11B name@5..15; immediate 284102849 = 0x10EF10C1).
        byte[] memberChange = Reply(20, 0xA4, 0x14);
        memberChange[8] = 3;
        GameProtocol.WriteFixedString(memberChange.AsSpan(9, 11), "Changed");
        memberChange[16] = 0xDE; memberChange[17] = 0xAD; memberChange[18] = 0xBE; memberChange[19] = 0xEF;
        await ex.SendAsync(memberChange, ct);
        byte[] changeFrame = await ReadFrameAsync(client.Stream, 16, ct);
        Assert(changeFrame[0] == 0xC1 && changeFrame[1] == 16 && changeFrame[2] == 0xEF && changeFrame[3] == 0x10
            && changeFrame[4] == 3 && changeFrame.AsSpan(5, 7).SequenceEqual("Changed"u8)
            && changeFrame.AsSpan(12, 4).SequenceEqual(new byte[] { 0xDE, 0xAD, 0xBE, 0xEF }),
            "XSV-50 0xA4/14 produces native 16B C1 10 EF 10 and forwards [16..19] through [12..15]");

        byte[] error = Reply(12, 0xA4, 0x17); error[8] = 1;
        await ex.SendAsync(error, ct);
        Assert((await ReadFrameAsync(client.Stream, 4, ct)).SequenceEqual(new byte[] { 0xC1, 4, 0x3C, 12 }),
            "E-5 friend rejection reaches client as native 3C/12");

        byte[] forwarded = Reply(44, 0xA4, 0x18); forwarded[8] = 1;
        GameProtocol.WriteFixedString(forwarded.AsSpan(12, 10), "Hero");
        GameProtocol.WriteFixedString(forwarded.AsSpan(23, 10), "Applicant");
        BinaryPrimitives.WriteInt32LittleEndian(forwarded.AsSpan(36), 321); forwarded[40] = 7;
        await ex.SendAsync(forwarded, ct);
        byte[] character = await ex.WaitFrameAsync(TimeSpan.FromSeconds(3), ct);
        Assert(character.Length == 52 && character[2] == 0xA4 && character[3] == 5
            && character[12] == 1 && character[13] == 1
            && character.AsSpan(15, 10).SequenceEqual(forwarded.AsSpan(12, 10))
            && character.AsSpan(26, 10).SequenceEqual(forwarded.AsSpan(23, 10))
            && BinaryPrimitives.ReadInt32LittleEndian(character.AsSpan(44)) == 321 && character[49] == 7,
            "E-6 character forward returns 52B approval upstream with peer identity/level/class");

        byte[] failure = Reply(56, 0xBF, 1); failure[8] = 2;
        await ex.SendAsync(failure, ct);
        byte[] helper = await ReadFrameAsync(client.Stream, 20, ct);
        Assert(helper[2] == 0xBF && helper[3] == 0x80 && helper[4] == 100,
            "E-7 helper failure resets state and returns 20B BF/80");

        byte[] success = Reply(56, 0xBF, 1);
        GameProtocol.WriteFixedString(success.AsSpan(9, 11), "Assistant");
        await ex.SendAsync(success, ct);
        byte[] invite = await ex.WaitFrameAsync(TimeSpan.FromSeconds(3), ct);
        Assert(invite[2] == 0xA4 && invite[3] == 0x16
            && GameProtocol.ReadFixedString(invite.AsSpan(36, 11)) == "Assistant",
            "E-7 helper success starts the assistant invitation through EXDS");

        // R-8: native case 7 has no local-leader identity gate. Its [8] session route and
        // mirror-state predicates are sufficient to clear a non-leader's stale matching state.
        byte[] quit = Reply(20, 0xA4, 7);
        BinaryPrimitives.WriteUInt32LittleEndian(quit.AsSpan(8), index); quit[16] = 1;
        long rejectedBeforeNative07 = host.ExOuterIdentityRejected;
        await ex.SendAsync(quit, ct);
        await WaitUntilAsync(() =>
        {
            lock (matchingState) return matchingState.PartySerial == -1 && !matchingState.Registered;
        }, ct);
        lock (matchingState)
            Assert(matchingState.PartySerial == -1 && !matchingState.Registered,
                "R-8 non-leader 0xA4/07 clears matching state under the native mirror-state gates");
        Assert(host.ExOuterIdentityRejected == rejectedBeforeNative07,
            "R-8 native 0xA4/07 handling does not reject by local party leadership");
    }
}
