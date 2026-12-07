using System;
using System.IO;
using System.IO.Compression;
using UnityEngine;

public static class P2PInvitationValidation
{
    static int checks;
    static void Check(bool success, string detail)
    { if (!success) throw new Exception(detail); checks++; }
    static void Reject(string text, string kind)
    {
        bool rejected = false;
        try { P2PInvitation.Decode(text, kind); } catch (FormatException) { rejected = true; }
        Check(rejected, "Invalid signature accepted: " + text.Substring(0, Math.Min(6, text.Length)) + " chars=" + text.Length);
    }
    public static void CheckCodec()
    {
        checks = 0;
        var random = new System.Random(481516);
        for (int sample = 0; sample < 32; sample++)
        {
            var id = new byte[16]; random.NextBytes(id); string session = new Guid(id).ToString("N");
            string sdp = "v=0\r\nm=application 9 UDP/DTLS/SCTP webrtc-datachannel\r\na=ice-ufrag:abcd\r\na=ice-pwd:secret\r\na=label:Hevonen äö 漢字\r\n";
            for (int i = 0; i <= sample; i++) sdp += $"a=candidate:{i} 1 udp 2122260223 192.0.2.{i + 1} {random.Next(10000, 60000)} typ host\r\n";
            foreach (string kind in new[] { "O", "A" })
            {
                string modern = P2PInvitation.Encode(kind, session, sdp), legacy = P2PInvitation.Encode(kind, session, sdp, false);
                Check(modern.Length <= legacy.Length, "Compact signature became longer");
                foreach (string encoded in new[] { modern, legacy })
                {
                    var decoded = P2PInvitation.Decode("`\n" + encoded.Insert(20, "\n\t\u200b ") + "`", kind);
                    Check(decoded.sessionId == session && decoded.sdp == sdp, "SDP/session changed during compression");
                    Reject(encoded, kind == "O" ? "A" : "O");
                    Reject(encoded.Substring(0, encoded.Length / 2), kind);
                    Reject(encoded.Substring(0, encoded.Length - 8), kind);
                }
                Check(modern.StartsWith("HA2."), "Expected compact format for representative SDP");
                // A valid DEFLATE stream carrying a changed byte must still fail
                // the application checksum, rather than silently changing SDP.
                string base64 = modern.Substring(6).Replace('-', '+').Replace('_', '/');
                byte[] compressed = Convert.FromBase64String(base64.PadRight((base64.Length + 3) / 4 * 4, '='));
                byte[] payload;
                using (var output = new MemoryStream())
                {
                    using (var input = new MemoryStream(compressed))
                    using (var zip = new DeflateStream(input, CompressionMode.Decompress)) zip.CopyTo(output);
                    payload = output.ToArray();
                }
                payload[20] ^= 1;
                Reject(Raw("HA2", kind, payload, false), kind);
            }
        }
        foreach (string input in new[] { "", "bad signature", "HA2.O.not-base64", new string('A', 65537) }) Reject(input, "O");
        Reject(Raw("HA2", "O", new byte[65537], false), "O");
        Reject(Raw("HA1", "O", new byte[65537], true), "O");
        bool oversized = false;
        try { P2PInvitation.Encode("O", Guid.NewGuid().ToString("N"), new string('x', 65537)); }
        catch (FormatException) { oversized = true; }
        Check(oversized, "Encoder accepted oversized SDP");
        Debug.Log("INVITATION_CODEC_PASS: " + checks + " checks; exact SDP, Unicode, legacy, wrapping, corruption, truncation and expansion limits");
    }
    static string Raw(string version, string kind, byte[] payload, bool gzip)
    {
        using (var output = new MemoryStream())
        {
            using (Stream zip = gzip ? (Stream)new GZipStream(output, System.IO.Compression.CompressionLevel.Optimal, true)
                : new DeflateStream(output, System.IO.Compression.CompressionLevel.Optimal, true)) zip.Write(payload, 0, payload.Length);
            return version + "." + kind + "." + Convert.ToBase64String(output.ToArray()).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }
    }
    public static void CheckNative(string encoded, string kind)
    {
        var signature = P2PInvitation.Decode(encoded, kind);
        string legacy = P2PInvitation.Encode(kind, signature.sessionId, signature.sdp, false);
        string packed = P2PInvitation.Encode(kind, signature.sessionId, signature.sdp);
        Check(P2PInvitation.Decode(packed, kind).sdp == signature.sdp && packed.Length <= legacy.Length, "Native SDP packing changed data");
        Debug.Log($"SIGNATURE_SIZE: {kind} legacyChars={legacy.Length} compactChars={packed.Length} savedPercent={(legacy.Length - packed.Length) * 100f / legacy.Length:F1}");
    }
}
