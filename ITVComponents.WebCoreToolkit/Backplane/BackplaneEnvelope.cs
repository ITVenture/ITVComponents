using System;
using System.Text.Json;
using ITVComponents.Helpers;
using ITVComponents.Logging;

namespace ITVComponents.WebCoreToolkit.Backplane
{
    /// <summary>
    /// The identity of this application instance on the <see cref="IChangeBackplane"/>. One per service provider,
    /// so a node recognizes - and drops - its own messages when the transport echoes them.
    /// </summary>
    public sealed class BackplaneNode
    {
        /// <summary>The node id, unique per instance.</summary>
        public string Id { get; } = Guid.NewGuid().ToString("N");
    }

    /// <summary>
    /// Wraps a payload with the sending node, so a receiver can drop its own messages.
    /// </summary>
    public static class BackplaneEnvelope
    {
        private sealed class Envelope<T>
        {
            public string Node { get; set; }

            public T Body { get; set; }
        }

        /// <summary>
        /// Serializes a payload together with the sending node.
        /// </summary>
        /// <typeparam name="T">the payload type</typeparam>
        /// <param name="node">the sending node</param>
        /// <param name="body">the payload</param>
        /// <returns>the message text</returns>
        public static string Wrap<T>(BackplaneNode node, T body)
            => JsonSerializer.Serialize(new Envelope<T> { Node = node.Id, Body = body });

        /// <summary>
        /// Reads a message of another node. False for the own node's messages and for unreadable ones (logged).
        /// </summary>
        /// <typeparam name="T">the payload type</typeparam>
        /// <param name="node">the receiving node</param>
        /// <param name="channel">the channel, for the log</param>
        /// <param name="message">the message text</param>
        /// <param name="body">the payload</param>
        /// <returns>true when a foreign message was read</returns>
        public static bool TryUnwrap<T>(BackplaneNode node, string channel, string message, out T body)
        {
            body = default;
            try
            {
                var envelope = JsonSerializer.Deserialize<Envelope<T>>(message);
                if (envelope == null)
                {
                    LogEnvironment.LogEvent($"Backplane message on '{channel}' was empty and is ignored.", LogSeverity.Warning);
                    return false;
                }

                if (envelope.Node == node.Id)
                {
                    return false;
                }

                body = envelope.Body;
                return true;
            }
            catch (Exception ex)
            {
                LogEnvironment.LogEvent($"Backplane message on '{channel}' could not be read and is ignored: {ex.OutlineException()}", LogSeverity.Error);
                return false;
            }
        }
    }
}
