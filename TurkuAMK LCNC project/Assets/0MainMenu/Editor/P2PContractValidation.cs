using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class P2PContractValidation
{
    [MenuItem("Tools/P2P/Validate contract setup")]
    public static void Run()
    {
        try
        {
            ValidateSignatures();
            var scene = EditorSceneManager.OpenPreviewScene(GameFlow.MainMenuScenePath);
            try
            {
                var dialog = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<P2PContractDialog>()).Single();
                Require(dialog.GetComponent<P2PSession>() && dialog.GetComponent<P2PSetupMenu>(), "Contract/session menu wiring");
                var settings = new SerializedObject(dialog);
                var paper = settings.FindProperty("paperSprite").objectReferenceValue as Sprite;
                Require(paper && paper.rect.size == new Vector2(1024, 1536) && paper.texture.filterMode == FilterMode.Point,
                    "Paper is missing, sliced into pieces or filtered differently");
                foreach (string name in new[] { "documentFont", "signatureFont" })
                {
                    var font = settings.FindProperty(name).objectReferenceValue as Font;
                    Require(font && ((TrueTypeFontImporter)AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(font))).includeFontData,
                        "Contract font data is not included: " + name);
                }
                foreach (string name in new[] { "textShader", "blurShader" })
                {
                    var shader = settings.FindProperty(name).objectReferenceValue as Shader;
                    Require(shader && shader.isSupported && !ShaderUtil.ShaderHasError(shader), "Contract shader missing/failed: " + name);
                }
                Require(settings.FindProperty("paperClick").objectReferenceValue &&
                    settings.FindProperty("paperSwoosh").objectReferenceValue, "Paper click/motion sounds missing");
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }

            Require(AssetDatabase.GUIDToAssetPath("b57603c7a00b379439254d4f49d1d5b2") == "Assets/MainGameScripts/P2PSession.cs" &&
                AssetDatabase.GUIDToAssetPath("1581c287318275240aadccd71d8f1d61") == "Assets/MainGameScripts/MainGame.cs",
                "Renamed scripts lost their original scene identities");
            Debug.Log("P2P_CONTRACT_VALIDATION_PASS");
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }
        catch (Exception error)
        {
            Debug.LogException(error);
            if (Application.isBatchMode) EditorApplication.Exit(1);
            else throw;
        }
    }

    private static void ValidateSignatures()
    {
        string id = Guid.NewGuid().ToString("N");
        string sdp = "v=0\r\nm=application 9 UDP/DTLS/SCTP webrtc-datachannel\r\na=candidate:1 1 udp 1 192.168.1.10 12345 typ host\r\n";
        string offer = P2PInvitation.Encode("O", id, sdp);
        string wrapped = offer.Substring(0, 40) + "\n\t " + offer.Substring(40);
        var decoded = P2PInvitation.Decode(wrapped, "O");
        Require(decoded.sessionId == id && decoded.sdp == sdp, "Chat-wrapped signature does not preserve the SDP/session");
        foreach (var invalid in new[] { "", "plain text", "HA1.O.not-base64", offer.Substring(0, offer.Length / 2),
            P2PInvitation.Encode("A", id, sdp), P2PInvitation.Encode("O", id, "v=0\r\nm=application 9"),
            P2PInvitation.Encode("O", id, sdp + new string('x', 70000)) })
        {
            bool rejected = false;
            try { P2PInvitation.Decode(invalid, "O"); }
            catch (FormatException) { rejected = true; }
            Require(rejected, "An incomplete, wrong-role or oversized signature was accepted");
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
