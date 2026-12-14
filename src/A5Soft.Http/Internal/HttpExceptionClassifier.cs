using System;
using System.IO;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Authentication;

namespace A5Soft.Http.Internal
{
    /// <summary>
    /// The default classification of the exceptions thrown while executing a request.
    /// </summary>
    internal static class HttpExceptionClassifier
    {
        /// <summary>
        /// Whether the exception is a network level (or timeout) exception that should be
        /// reported as <see cref="HttpException"/>. Other exceptions are programming errors
        /// and are not wrapped. Cancellation by the caller must be handled before this check.
        /// </summary>
        public static bool IsNetworkException(Exception ex)
        {
            return ex is OperationCanceledException || ex is TimeoutException
                || (ex is HttpRequestException && !(ex is HttpException))
                || ex is IOException || ex is SocketException
                || ex is AuthenticationException;
        }

        /// <summary>
        /// Gets the failure kind for a network level exception.
        /// </summary>
        public static HttpFailureKind GetFailureKind(Exception ex)
        {
            if (ex is OperationCanceledException) return HttpFailureKind.Timeout;
            if (null != Find<TimeoutException>(ex)) return HttpFailureKind.Timeout;     // e.g. no data while reading
            if (null != Find<AuthenticationException>(ex)) return HttpFailureKind.Tls;
            return HttpFailureKind.Network;
        }

        /// <summary>
        /// Whether the network level exception might be resolved by retrying the request.
        /// </summary>
        public static bool IsTransient(Exception ex)
        {
            // the caller cancellation is handled before; this is a timeout
            if (ex is OperationCanceledException) return true;
            if (null != Find<TimeoutException>(ex)) return true;

            // TLS handshake or certificate validation failure, will not go away
            if (null != Find<AuthenticationException>(ex)) return false;

            // unsupported scheme, invalid proxy configuration, etc.
            if (null != Find<NotSupportedException>(ex)) return false;

            var socketException = Find<SocketException>(ex);
            if (null != socketException) return IsTransientSocketError(socketException.SocketErrorCode);

            // HttpRequestException without a socket error (e.g. "response ended prematurely"),
            // IOException while reading the response body
            return true;
        }


        private static bool IsTransientSocketError(SocketError code)
        {
            switch (code)
            {
                case SocketError.ConnectionRefused:
                case SocketError.ConnectionReset:
                case SocketError.ConnectionAborted:
                case SocketError.TimedOut:
                case SocketError.HostUnreachable:
                case SocketError.HostDown:
                case SocketError.NetworkUnreachable:
                case SocketError.NetworkDown:
                case SocketError.NetworkReset:
                case SocketError.NotConnected:
                case SocketError.Shutdown:
                case SocketError.TryAgain:
                case SocketError.HostNotFound:
                case SocketError.NoBufferSpaceAvailable:
                case SocketError.SystemNotReady:
                    return true;
                default:
                    return false;
            }
        }

        private static T Find<T>(Exception ex) where T : Exception
        {
            var current = ex;
            var depth = 0;
            while (null != current && depth < 16)
            {
                if (current is T match) return match;
                current = current.InnerException;
                depth++;
            }
            return null;
        }
    }
}
