using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using UnityEngine;

/// <summary>Versioned, chat-friendly, non-trickle invitations containing the complete SDP.</summary>
public static class P2PInvitation
{
    private const int MaxBytes = 65536;

    [Serializable]
    public sealed class Signature
    {
        public int version = 1;
        public string sessionId;
        public string sdp;
    }

    public static string Encode(string kind, string sessionId, string sdp)
    {
        var data = Encoding.UTF8.GetBytes(JsonUtility.ToJson(new Signature { sessionId = sessionId, sdp = sdp }));
        using (var output = new MemoryStream())
        {
            using (var zip = new GZipStream(output, System.IO.Compression.CompressionLevel.Optimal, true)) zip.Write(data, 0, data.Length);
            return "HA1." + kind + "." + Convert.ToBase64String(output.ToArray()).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }
    }

    public static Signature Decode(string text, string expectedKind)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new FormatException("Paste your peer's signature first.");
        if (text.Length > MaxBytes) throw new FormatException("That signature is too long. Copy it again using Copy signature.");
        var cleaned = new StringBuilder(text.Length);
        foreach (char c in text)
            if (!char.IsWhiteSpace(c) && c != '\u200b' && c != '`') cleaned.Append(c);
        string value = cleaned.ToString();
        string prefix = "HA1." + expectedKind + ".";
        if (!value.StartsWith(prefix, StringComparison.Ordinal))
            throw new FormatException(expectedKind == "O"
                ? "This paper needs Player 1's offer signature (HA1.O)."
                : "This paper needs Player 2's answer signature (HA1.A), not another offer.");
        try
        {
            string encoded = value.Substring(prefix.Length).Replace('-', '+').Replace('_', '/');
            encoded = encoded.PadRight((encoded.Length + 3) / 4 * 4, '=');
            byte[] bytes = Convert.FromBase64String(encoded);
            using (var input = new MemoryStream(bytes))
            using (var zip = new GZipStream(input, CompressionMode.Decompress))
            using (var output = new MemoryStream())
            {
                var buffer = new byte[4096];
                int count;
                while ((count = zip.Read(buffer, 0, buffer.Length)) > 0)
                {
                    if (output.Length + count > MaxBytes) throw new FormatException("That signature is too long.");
                    output.Write(buffer, 0, count);
                }
                var signature = JsonUtility.FromJson<Signature>(Encoding.UTF8.GetString(output.ToArray()));
                if (signature == null || signature.version != 1 || !Guid.TryParseExact(signature.sessionId, "N", out _) ||
                    string.IsNullOrEmpty(signature.sdp) || !signature.sdp.StartsWith("v=0", StringComparison.Ordinal) ||
                    !signature.sdp.Contains("m=application") || !signature.sdp.Contains("a=candidate:"))
                    throw new FormatException("That signature is incomplete. Ask your peer to copy it again.");
                return signature;
            }
        }
        catch (FormatException) { throw new FormatException("That signature could not be read. Copy the entire signature and try again."); }
        catch (Exception error) when (error is IOException || error is ArgumentException)
        { throw new FormatException("That signature could not be read. Copy the entire signature and try again."); }
    }
}
