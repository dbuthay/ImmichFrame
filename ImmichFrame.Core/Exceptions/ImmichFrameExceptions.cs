namespace ImmichFrame.Core.Exceptions
{
    public class ImmichFrameException : Exception
    {
        public ImmichFrameException() { }
        public ImmichFrameException(string? message) : base(message) { }
        public ImmichFrameException(string? message, Exception? innerException) : base(message, innerException) { }
    }

    public class AssetNotFoundException : ImmichFrameException
    {
        public AssetNotFoundException() : base() { }
        public AssetNotFoundException(string message) : base(message) { }
        public AssetNotFoundException(string message, Exception innerException) : base(message, innerException) { }
    }

    public class AlbumNotFoundException : ImmichFrameException
    {
        public AlbumNotFoundException() : base() { }
        public AlbumNotFoundException(string message) : base(message) { }
        public AlbumNotFoundException(string message, Exception innerException) : base(message, innerException) { }
    }
    public class PersonNotFoundException : ImmichFrameException
    {
        public PersonNotFoundException() : base() { }
        public PersonNotFoundException(string message) : base(message) { }
        public PersonNotFoundException(string message, Exception innerException) : base(message, innerException) { }
    }
    public class MemoryNotFoundException : ImmichFrameException
    {
        public MemoryNotFoundException() : base() { }
        public MemoryNotFoundException(string message) : base(message) { }
        public MemoryNotFoundException(string message, Exception innerException) : base(message, innerException) { }
    }
    public class SettingsNotValidException : ImmichFrameException
    {
        public SettingsNotValidException() : base() { }
        public SettingsNotValidException(string message) : base(message) { }
        public SettingsNotValidException(string message, Exception innerException) : base(message, innerException) { }
    }

    /// <summary>
    /// Immich refused a like, unlike or dislike from the frame. The message is meant for the person at the frame.
    /// </summary>
    public class FrameActionException : ImmichFrameException
    {
        public FrameActionException(string message) : base(message) { }
        public FrameActionException(string message, Exception innerException) : base(message, innerException) { }
    }
}
