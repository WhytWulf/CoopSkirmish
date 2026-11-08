using System;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace CoopSkirmish
{
    /// <summary>
    /// A short code for an IPv4 address and port (spec/18 decision 3): 48 bits as 10 Crockford
    /// base-32 characters plus a Luhn mod-32 check character, which catches every
    /// single-character typo and most swaps. Shown as XXXX-XXXX-XXX. No server involved.
    /// </summary>
    internal static class JoinCode
    {
        private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

        public static string Encode(IPAddress address, int port)
        {
            ulong value = 0;
            foreach (byte b in address.GetAddressBytes())
            {
                value = (value << 8) | b;
            }
            value = ((value << 16) | (uint)(port & 0xFFFF)) << 2;
            var symbols = new int[11];
            for (int i = 0; i < 10; i++)
            {
                symbols[i] = (int)((value >> ((9 - i) * 5)) & 31);
            }
            symbols[10] = CheckSymbol(symbols, 10);
            var text = new StringBuilder();
            for (int i = 0; i < 11; i++)
            {
                if (i == 4 || i == 8)
                {
                    text.Append('-');
                }
                text.Append(Alphabet[symbols[i]]);
            }
            return text.ToString();
        }

        public static bool TryDecode(string code, out IPEndPoint endPoint)
        {
            endPoint = null;
            var symbols = new System.Collections.Generic.List<int>();
            foreach (char raw in (code ?? "").ToUpperInvariant())
            {
                char c = raw == 'O' ? '0' : raw == 'I' || raw == 'L' ? '1' : raw;
                if (c == '-' || c == ' ')
                {
                    continue;
                }
                int index = Alphabet.IndexOf(c);
                if (index < 0)
                {
                    return false;
                }
                symbols.Add(index);
            }
            if (symbols.Count != 11 || CheckSymbol(symbols.ToArray(), 10) != symbols[10])
            {
                return false;
            }
            ulong value = 0;
            for (int i = 0; i < 10; i++)
            {
                value = (value << 5) | (uint)symbols[i];
            }
            if ((value & 3) != 0)
            {
                return false;
            }
            value >>= 2;
            int port = (int)(value & 0xFFFF);
            uint ip = (uint)(value >> 16);
            if (port == 0)
            {
                return false;
            }
            endPoint = new IPEndPoint(new IPAddress(new[] { (byte)(ip >> 24), (byte)(ip >> 16), (byte)(ip >> 8), (byte)ip }), port);
            return true;
        }

        // Luhn mod N over the first count symbols, N = 32.
        private static int CheckSymbol(int[] symbols, int count)
        {
            int factor = 2;
            int sum = 0;
            for (int i = count - 1; i >= 0; i--)
            {
                int addend = factor * symbols[i];
                factor = factor == 2 ? 1 : 2;
                sum += addend / 32 + addend % 32;
            }
            return (32 - sum % 32) % 32;
        }

        /// <summary>Accepts a join code, "host", or "host:port" (IPv4 or a DNS name).</summary>
        public static bool TryParse(string input, int defaultPort, out IPEndPoint endPoint, out string error)
        {
            endPoint = null;
            error = null;
            string text = (input ?? "").Trim();
            if (text.Length == 0)
            {
                error = "Enter the host's address or join code.";
                return false;
            }
            if (TryDecode(text, out endPoint))
            {
                return true;
            }
            string host = text;
            int port = defaultPort;
            int colon = text.LastIndexOf(':');
            if (colon > 0 && text.IndexOf(':') == colon)
            {
                host = text.Substring(0, colon);
                if (!int.TryParse(text.Substring(colon + 1), out port) || port < 1 || port > 65535)
                {
                    error = "The port after ':' must be a number from 1 to 65535.";
                    return false;
                }
            }
            if (!IPAddress.TryParse(host, out var address))
            {
                try
                {
                    address = Array.Find(Dns.GetHostAddresses(host), a => a.AddressFamily == AddressFamily.InterNetwork);
                }
                catch (Exception)
                {
                    address = null;
                }
                if (address == null)
                {
                    error = $"\"{text}\" is not a join code or an address that can be found.";
                    return false;
                }
            }
            if (address.AddressFamily != AddressFamily.InterNetwork)
            {
                error = "Only IPv4 addresses are supported.";
                return false;
            }
            endPoint = new IPEndPoint(address, port);
            return true;
        }
    }
}
