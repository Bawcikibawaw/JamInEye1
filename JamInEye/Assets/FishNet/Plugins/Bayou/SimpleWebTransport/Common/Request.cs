using System;
using System.Collections.Generic;
using System.Linq;

namespace JamesFrowen.SimpleWeb
{
    /// <summary>
    /// Represents a client's HTTP upgrade request to the WebSocket server.
    /// </summary>
    public class Request
    {
        private static readonly char[] lineSplitChars = new char[] { '\r', '\n' };
        private static readonly char[] headerSplitChars = new char[] { ':' };

        public string RequestLine;
        public Dictionary<string, string> Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public Request(string message)
        {
            if (string.IsNullOrEmpty(message))
            {
                RequestLine = string.Empty;
                return;
            }

            string[] all = message.Split(lineSplitChars, StringSplitOptions.RemoveEmptyEntries);
            RequestLine = all.Length > 0 ? all[0] : string.Empty;

            for (int i = 1; i < all.Length; i++)
            {
                string[] split = all[i].Split(headerSplitChars, 2, StringSplitOptions.RemoveEmptyEntries);
                if (split.Length == 2)
                {
                    Headers[split[0].Trim()] = split[1].Trim();
                }
            }
        }
    }
}
