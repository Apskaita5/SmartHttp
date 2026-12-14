using System;

namespace A5Soft.Http.Internal
{
    /// <summary>
    /// Marks an exception thrown by the download target (as opposed to the network).
    /// </summary>
    internal sealed class TargetStreamException : Exception
    {
        public TargetStreamException(Exception inner) : base(inner.Message, inner) { }
    }
}
