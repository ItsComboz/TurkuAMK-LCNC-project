using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Unity.WebRTC;

namespace HorsingAround.Networking
{
    /// <summary>Reads provider RTCIceServer JSON. Credentials stay in memory and out of invitations.</summary>
    public static class IceServerConfiguration
    {
        public const int MaximumJsonCharacters = 32768;
        private const int MaximumServers = 16, MaximumUrls = 64;
        private const string DiscoveryAttribute = "a=x-ha-stun:";

        // A TURN permission needs the answering peer's public IP. Host-only
        // candidates cannot supply that across NAT. Share discovery URLs, never
        // TURN credentials; the answering player still configures nothing.
        public static string AddOfferDiscovery(string sdp, RTCIceServer[] servers)
        {
            if (servers == null) return sdp;
            var urls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var result = new StringBuilder(sdp.TrimEnd('\r', '\n')).Append("\r\n");
            foreach (var server in servers) foreach (string url in server.urls)
            {
                int colon = url.IndexOf(':');
                string scheme = url.Substring(0, colon).ToLowerInvariant();
                string address = url.Substring(colon + 1).Split('?')[0];
                string discovery = (scheme == "turns" || scheme == "stuns" ? "stuns:" : "stun:") + address;
                if (urls.Add(discovery)) result.Append(DiscoveryAttribute).Append(discovery).Append("\r\n");
            }
            return result.ToString();
        }

        public static RTCIceServer[] ReadOfferDiscovery(ref string sdp)
        {
            var urls = new List<string>();
            var cleaned = new StringBuilder();
            foreach (string line in sdp.Split('\n'))
            {
                string value = line.TrimEnd('\r');
                if (!value.StartsWith(DiscoveryAttribute, StringComparison.Ordinal))
                { if (value.Length > 0) cleaned.Append(value).Append("\r\n"); continue; }
                string url = value.Substring(DiscoveryAttribute.Length);
                if (urls.Count >= MaximumUrls || ValidateUrl(url)
                    || !(url.StartsWith("stun:", StringComparison.OrdinalIgnoreCase) || url.StartsWith("stuns:", StringComparison.OrdinalIgnoreCase)))
                    throw new FormatException("Invalid address discovery information in the offer.");
                urls.Add(url);
            }
            sdp = cleaned.ToString();
            return urls.Count == 0 ? Array.Empty<RTCIceServer>() : new[] { new RTCIceServer { urls = urls.ToArray() } };
        }

        public static RTCIceServer[] Parse(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) throw new FormatException("Paste your provider's ICE servers JSON first.");
            if (json.Length > MaximumJsonCharacters) throw new FormatException("That ICE servers list is too long.");
            try
            {
                JToken root;
                using (var reader = new JsonTextReader(new StringReader(json)) { MaxDepth = 12, DateParseHandling = DateParseHandling.None })
                {
                    root = JToken.ReadFrom(reader, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
                    if (reader.Read()) throw new FormatException("Paste one JSON list or one iceServers object.");
                }
                if (root is JObject wrapper && wrapper.TryGetValue("iceServers", out var entries)) root = entries;
                if (root is JObject single && single["urls"] != null) root = new JArray(single);
                if (!(root is JArray list) || list.Count == 0 || list.Count > MaximumServers)
                    throw new FormatException("Use an ICE servers array, or an object containing iceServers.");
                int urlCount = 0;
                var result = new List<RTCIceServer>();
                foreach (var item in list)
                {
                    if (!(item is JObject server)) throw new FormatException("Each ICE server must be a JSON object.");
                    var source = server["urls"];
                    var urls = source?.Type == JTokenType.String ? new JArray(source) : source as JArray;
                    if (urls == null || urls.Count == 0 || (urlCount += urls.Count) > MaximumUrls)
                        throw new FormatException("Each server needs urls as a string or a non-empty array of strings.");
                    var normalized = new List<string>(); bool turn = false;
                    foreach (var value in urls)
                    {
                        if (value.Type != JTokenType.String) throw new FormatException("Server URLs must be strings.");
                        string url = value.Value<string>().Trim();
                        turn |= ValidateUrl(url); normalized.Add(url);
                    }
                    string username = ReadString(server, "username"), credential = ReadString(server, "credential");
                    if (username.Length > 1024 || credential.Length > 4096) throw new FormatException("The TURN credentials are too long.");
                    if (turn && (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(credential)))
                        throw new FormatException("TURN servers need both username and credential from your provider.");
                    string type = ReadString(server, "credentialType");
                    if (type.Length > 0 && !type.Equals("password", StringComparison.OrdinalIgnoreCase))
                        throw new FormatException("Use password-style TURN credentials.");
                    result.Add(new RTCIceServer { urls = normalized.ToArray(), username = username, credential = credential,
                        credentialType = RTCIceCredentialType.Password });
                }
                return result.ToArray();
            }
            catch (JsonException) { throw new FormatException("Invalid JSON. Paste the ICE servers list supplied by your provider."); }
        }

        private static string ReadString(JObject value, string name)
        {
            var token = value[name];
            if (token == null) return "";
            if (token.Type != JTokenType.String) throw new FormatException("ICE server " + name + " must be a string.");
            return token.Value<string>();
        }

        private static bool ValidateUrl(string value)
        {
            if (value.Length > 2048) throw new FormatException("An ICE server URL is too long.");
            int colon = value.IndexOf(':');
            string scheme = colon > 0 ? value.Substring(0, colon).ToLowerInvariant() : "";
            if (scheme != "turn" && scheme != "turns" && scheme != "stun" && scheme != "stuns")
                throw new FormatException("Use stun:, stuns:, turn: or turns: server URLs.");
            string address = value.Substring(colon + 1);
            int query = address.IndexOf('?');
            if (query >= 0)
            {
                string transport = address.Substring(query);
                if (!transport.Equals("?transport=udp", StringComparison.OrdinalIgnoreCase)
                    && !transport.Equals("?transport=tcp", StringComparison.OrdinalIgnoreCase))
                    throw new FormatException("An ICE URL query must be transport=udp or transport=tcp.");
                address = address.Substring(0, query);
            }
            if (address.StartsWith("//", StringComparison.Ordinal) || !Uri.TryCreate("http://" + address, UriKind.Absolute, out var uri)
                || string.IsNullOrEmpty(uri.Host) || uri.UserInfo.Length != 0 || uri.AbsolutePath != "/" || uri.Query.Length != 0
                || uri.Fragment.Length != 0 || uri.Port <= 0 || uri.Port > 65535 || address.IndexOfAny(new[] { ' ', '\t', '\r', '\n' }) >= 0)
                throw new FormatException("An ICE URL needs a hostname or IP address and an optional port.");
            return scheme == "turn" || scheme == "turns";
        }

        public static bool HasTurn(RTCIceServer[] servers)
        {
            if (servers == null) return false;
            foreach (var server in servers) foreach (string url in server.urls)
                if (url.StartsWith("turn:", StringComparison.OrdinalIgnoreCase) || url.StartsWith("turns:", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
    }
}
