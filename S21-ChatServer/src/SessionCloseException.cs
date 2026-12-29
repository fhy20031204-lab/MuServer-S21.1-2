namespace MuServer.ChatServer;

/// <summary>Native closes the socket without banning the source IP.</summary>
internal sealed class SessionCloseException(string message) : Exception(message);
