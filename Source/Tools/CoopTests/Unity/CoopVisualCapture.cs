using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Rendering;
using static UnityEngine.Object;
public static class CoopVisualCapture
{
    // Editor batch mode may retain its fixed Game View size; the separate
    // native-player review captures its actual window size.
    public static void SetResolution(int width,int height) => Screen.SetResolution(width,height,FullScreenMode.Windowed);
    public static void Save(string captures, string name, int width = 1920, int height = 1080)
    {
        var camera = Camera.main; var target = new RenderTexture(width, height, 24);
        var oldTarget = camera.targetTexture; camera.targetTexture = target;
        // RectMask2D caches overlay-space culling. A temporary camera-space
        // composition must rebuild meshes without that stale cached rectangle.
        var masks = FindObjectsByType<RectMask2D>().Where(m => m.enabled).ToArray();
        foreach (var mask in masks) mask.enabled = false;
        var canvases = FindObjectsByType<Canvas>().Where(c => c.isRootCanvas && c.enabled && c.renderMode == RenderMode.ScreenSpaceOverlay).ToArray();
        foreach (var canvas in canvases) { canvas.renderMode = RenderMode.ScreenSpaceCamera; canvas.worldCamera = camera; canvas.planeDistance = 1; }
        foreach (var canvas in canvases)
            if(canvas.TryGetComponent<CanvasScaler>(out var scaler))scaler.SendMessage("Handle",SendMessageOptions.DontRequireReceiver);
        Canvas.ForceUpdateCanvases();
        foreach (var dialog in FindObjectsByType<P2PContractDialog>())
            if (dialog.IsOpen) dialog.SendMessage("LateUpdate", SendMessageOptions.DontRequireReceiver);
        Canvas.ForceUpdateCanvases();
        var guide=FindFirstObjectByType<PaperHelpMenu>();
        if(PaperHelpMenu.IsOpen&&guide)
        {
            var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
            typeof(PaperHelpMenu).GetField("fitted",flags).SetValue(guide,false);
            typeof(PaperHelpMenu).GetMethod("FitPaper",flags).Invoke(guide,null);
            Canvas.ForceUpdateCanvases();
        }
        foreach(var notice in FindObjectsByType<HorsingAround.Networking.RevivePromptView>())notice.SendMessage("LateUpdate",SendMessageOptions.DontRequireReceiver);
        foreach(var badge in FindObjectsByType<HorsingAround.Networking.PlayerPeerIndicator>())badge.SendMessage("LateUpdate",SendMessageOptions.DontRequireReceiver);
        // Recompute SDF scale after converting overlay canvases to camera space.
        // A cached overlay scale produces smoothed rectangles in a manual draw.
        foreach (var text in FindObjectsByType<TMPro.TMP_Text>()) if(text.isActiveAndEnabled) text.ForceMeshUpdate(true,true);
        var draws = new List<(Mesh mesh, Matrix4x4 matrix, Material material)>();
        foreach (var graphic in FindObjectsByType<Graphic>().Where(g => g.isActiveAndEnabled && g.canvas && g.canvas.rootCanvas.enabled)
            .OrderBy(g => g.canvas.sortingOrder).ThenBy(g => g.canvasRenderer.absoluteDepth))
        {
            // CanvasRenderer.GetMesh drops TMP's packed UV0.zw on this Unity
            // version. TMP's own mesh retains the SDF scale needed by its shader.
            var source = graphic is TMPro.TMP_Text text ? text.mesh : graphic.canvasRenderer.GetMesh();
            if (!source || source.vertexCount == 0) continue;
            var mesh = Instantiate(source); var material = new Material(graphic.materialForRendering);
            // TMP binds its atlas on the material; Graphic.mainTexture is white.
            // Overwriting it turns correctly rendered text into opaque quads.
            if (!(graphic is TMPro.TMP_Text)) material.SetTexture("_MainTex", graphic.mainTexture);
            material.DisableKeyword("UNITY_UI_CLIP_RECT");
            draws.Add((mesh, graphic.transform.localToWorldMatrix, material));
        }
        foreach (var canvas in canvases) canvas.enabled = false;
        camera.Render(); var commands = new CommandBuffer(); commands.SetRenderTarget(target); commands.SetViewport(new Rect(0, 0, width, height));
        commands.SetViewProjectionMatrices(camera.worldToCameraMatrix, camera.projectionMatrix);
        // A manual draw outside the camera pass needs explicit projection and
        // viewport parameters for TMP's SDF pixel scale at the capture size.
        commands.SetGlobalMatrix("glstate_matrix_projection", camera.projectionMatrix);
        commands.SetGlobalVector("_ScreenParams", new Vector4(width, height, 1f + 1f / width, 1f + 1f / height));
        commands.SetGlobalFloat("unity_GUIZTestMode", (float)CompareFunction.Always);
        foreach (var draw in draws) commands.DrawMesh(draw.mesh, draw.matrix, draw.material);
        Graphics.ExecuteCommandBuffer(commands); commands.Release();
        foreach (var canvas in canvases) { canvas.enabled = true; canvas.renderMode = RenderMode.ScreenSpaceOverlay; }
        foreach (var mask in masks) mask.enabled = true;
        var active = RenderTexture.active; RenderTexture.active = target;
        var image = new Texture2D(width, height, TextureFormat.RGB24, false); image.ReadPixels(new Rect(0, 0, width, height), 0, 0); image.Apply();
        File.WriteAllBytes(Path.Combine(captures, name), image.EncodeToPNG());
        var crop = new Texture2D(480, 380, TextureFormat.RGB24, false); crop.ReadPixels(new Rect(0, height - 380, 480, 380), 0, 0); crop.Apply();
        File.WriteAllBytes(Path.Combine(captures, "hud-" + name), crop.EncodeToPNG());
        RenderTexture.active = active; camera.targetTexture = oldTarget;
        foreach (var draw in draws) { Destroy(draw.mesh); Destroy(draw.material); }
        Destroy(image); Destroy(crop); target.Release(); Destroy(target);
    }

}
