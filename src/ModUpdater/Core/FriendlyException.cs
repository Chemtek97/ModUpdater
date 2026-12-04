using System;

namespace ModUpdater.Core
{
    /// <summary>Fehler mit einer für Endnutzer verständlichen (deutschen) Meldung.</summary>
    public sealed class FriendlyException : Exception
    {
        public FriendlyException(string message) : base(message) { }
        public FriendlyException(string message, Exception inner) : base(message, inner) { }
    }
}
