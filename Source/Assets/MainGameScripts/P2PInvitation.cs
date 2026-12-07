using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using UnityEngine;

/// <summary>Versioned, compressed copy/paste invitations carrying the gathered SDP.</summary>
public static class P2PInvitation
{
    private const int MaxBytes = 65536;
    private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);

    [Serializable]
    public sealed class Signature
    {
        public int version = 1;
        public string sessionId;
        public string sdp;
    }

    public static string Encode(string kind, string sessionId, string sdp, bool compact = true)
    {
        if ((kind != "O" && kind != "A") || !Guid.TryParseExact(sessionId, "N", out var session) || string.IsNullOrEmpty(sdp))
            throw new ArgumentException("A signature needs an offer/answer kind, a session ID and an SDP.");
        var data = Encoding.UTF8.GetBytes(JsonUtility.ToJson(new Signature { sessionId = sessionId, sdp = sdp }));
        string legacy = data.Length <= MaxBytes ? Pack("HA1", kind, data, true) : null;
        if (!compact) return legacy ?? throw new FormatException("That signature is too long.");

        // HA2 stores the UUID in 16 bytes and the SDP verbatim, avoiding JSON
        // keys/escaping and the GZip wrapper. No ICE, DTLS or SDP fields are cut.
        byte[] text = StrictUtf8.GetBytes(sdp);
        if (text.Length > MaxBytes - 20) throw new FormatException("That signature is too long.");
        var payload = new byte[16 + text.Length + 4];
        Buffer.BlockCopy(session.ToByteArray(), 0, payload, 0, 16);
        Buffer.BlockCopy(text, 0, payload, 16, text.Length);
        uint checksum = Checksum(payload, payload.Length - 4);
        for (int i = 0; i < 4; i++) payload[payload.Length - 4 + i] = (byte)(checksum >> (24 - i * 8));
        string result = Pack("HA2", kind, payload, false);
        if (legacy != null && legacy.Length <= result.Length) result = legacy;
        if (result.Length > MaxBytes) throw new FormatException("That signature is too long.");
        return result;
    }

    private static string Pack(string version, string kind, byte[] data, bool gzip)
    {
        using (var output = new MemoryStream())
        {
            using (Stream zip = gzip ? (Stream)new GZipStream(output, System.IO.Compression.CompressionLevel.Optimal, true)
                : new DeflateStream(output, System.IO.Compression.CompressionLevel.Optimal, true)) zip.Write(data, 0, data.Length);
            return version + "." + kind + "." + Convert.ToBase64String(output.ToArray()).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }
    }

    private static Signature UnpackCompact(byte[] data)
    {
        if (data.Length <= 20) throw new FormatException("Incomplete signature.");
        int length = data.Length - 4;
        uint expected = 0;
        for (int i = length; i < data.Length; i++) expected = (expected << 8) | data[i];
        if (Checksum(data, length) != expected) throw new FormatException("Damaged signature.");
        var session = new byte[16]; Buffer.BlockCopy(data, 0, session, 0, 16);
        return new Signature { version = 2, sessionId = new Guid(session).ToString("N"), sdp = StrictUtf8.GetString(data, 16, length - 16) };
    }

    // Detect accidental copy/truncation errors, as GZip's checksum did in HA1.
    private static uint Checksum(byte[] data, int length)
    {
        uint a = 1, b = 0;
        for (int i = 0; i < length; i++) { a = (a + data[i]) % 65521; b = (b + a) % 65521; }
        return (b << 16) | a;
    }

    public static Signature Decode(string text, string expectedKind)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new FormatException("Paste your peer's signature first.");
        if (text.Length > MaxBytes) throw new FormatException("That signature is too long. Copy it again using Copy signature.");
        var cleaned = new StringBuilder(text.Length);
        foreach (char c in text)
            if (!char.IsWhiteSpace(c) && c != '\u200b' && c != '`') cleaned.Append(c);
        string value = cleaned.ToString();
        bool compact = value.StartsWith("HA2." + expectedKind + ".", StringComparison.Ordinal);
        string prefix = (compact ? "HA2." : "HA1.") + expectedKind + ".";
        if (!value.StartsWith(prefix, StringComparison.Ordinal))
            throw new FormatException(expectedKind == "O"
                ? "This paper needs Player 1's offer signature (HA2.O or HA1.O)."
                : "This paper needs Player 2's answer signature (HA2.A or HA1.A), not another offer.");
        try
        {
            string encoded = value.Substring(prefix.Length).Replace('-', '+').Replace('_', '/');
            encoded = encoded.PadRight((encoded.Length + 3) / 4 * 4, '=');
            byte[] bytes = Convert.FromBase64String(encoded);
            using (var input = new MemoryStream(bytes))
            using (Stream zip = compact ? (Stream)new DeflateStream(input, CompressionMode.Decompress)
                : new GZipStream(input, CompressionMode.Decompress))
            using (var output = new MemoryStream())
            {
                var buffer = new byte[4096];
                int count;
                while ((count = zip.Read(buffer, 0, buffer.Length)) > 0)
                {
                    if (output.Length + count > MaxBytes) throw new FormatException("That signature is too long.");
                    output.Write(buffer, 0, count);
                }
                var decoded = output.ToArray();
                if (!compact) ValidateLegacyFooter(bytes, decoded);
                var signature = compact ? UnpackCompact(decoded) : JsonUtility.FromJson<Signature>(StrictUtf8.GetString(decoded));
                if (signature == null || signature.version != (compact ? 2 : 1) || !Guid.TryParseExact(signature.sessionId, "N", out _) ||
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

    private static void ValidateLegacyFooter(byte[] compressed, byte[] decoded)
    {
        // Some Unity/Mono versions return partial GZip data without rejecting a
        // missing footer. Check both fields explicitly before accepting HA1.
        if (compressed.Length < 18 || ReadUInt32(compressed, compressed.Length - 4) != decoded.Length)
            throw new FormatException("Incomplete signature.");
        uint crc = uint.MaxValue;
        foreach (byte value in decoded)
        {
            crc ^= value;
            for (int bit = 0; bit < 8; bit++) crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0xedb88320u : 0u);
        }
        if (~crc != ReadUInt32(compressed, compressed.Length - 8)) throw new FormatException("Damaged signature.");
    }

    private static uint ReadUInt32(byte[] data, int index) => (uint)data[index] | ((uint)data[index + 1] << 8)
        | ((uint)data[index + 2] << 16) | ((uint)data[index + 3] << 24);
}
