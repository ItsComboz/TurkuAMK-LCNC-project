// Local validation: copy this file into Assets/Editor in an isolated project,
// then run Unity with -executeMethod StageHealthBarValidation.Run.
using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

[InitializeOnLoad]
public static class StageHealthBarValidation
{
    static bool finished;
    static StageHealthBarValidation(){EditorApplication.playModeStateChanged+=Changed;}
    public static void Run()
    {
        try
        {
            var scene=EditorSceneManager.OpenScene(GameFlow.FirstStageScenePath);
            var hud=UnityEngine.Object.FindObjectsByType<StageHealthBar>().Single();
            var sprite=new SerializedObject(hud).FindProperty("healthFrame").objectReferenceValue as Sprite;
            Check(sprite && sprite.rect.size==new Vector2(2172,724),"Whole source sprite, no resizing/slicing");
            var importer=AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(sprite)) as TextureImporter;
            Check(importer.spriteImportMode==SpriteImportMode.Single && importer.filterMode==FilterMode.Point && !importer.mipmapEnabled,"Pixel-art import");
            var canvas=hud.GetComponent<Canvas>();canvas.renderMode=RenderMode.WorldSpace;
            hud.GetComponent<CanvasScaler>().enabled=false;
            foreach(var size in new[]{new Vector2(1920,1080),new Vector2(1280,720),new Vector2(1024,768),new Vector2(2560,1080),new Vector2(1080,1920)})
            {
                ((RectTransform)canvas.transform).sizeDelta=size;
                Canvas.ForceUpdateCanvases();typeof(StageHealthBar).GetMethod("LateUpdate",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(hud,null);Canvas.ForceUpdateCanvases();
                var bar=hud.transform.Find("Stage health HUD (generated)/Player health") as RectTransform;
                Check(bar && bar.anchoredPosition.x>0 && bar.anchoredPosition.y<0,"Top-left padding");
                Check(bar.anchoredPosition.x+bar.rect.width<=size.x && -bar.anchoredPosition.y+bar.rect.height<=size.y,"Responsive HUD stays inside canvas "+size);
                Check(Mathf.Abs(bar.rect.height/bar.rect.width-373f/2116)<.001f,"Artwork aspect preserved size="+size+", rect="+bar.rect+", sprite="+bar.Find("Health frame").GetComponent<Image>().sprite.rect);
            }
            EditorSceneManager.OpenScene(GameFlow.FirstStageScenePath);
            EditorSceneManager.playModeStartScene=AssetDatabase.LoadAssetAtPath<SceneAsset>(GameFlow.FirstStageScenePath);
            SessionState.SetBool("StageHealthBarValidation",true);
            Application.logMessageReceived+=Log;
            double deadline=EditorApplication.timeSinceStartup+100;
            EditorApplication.update+=()=>{if(!finished && EditorApplication.timeSinceStartup>deadline)Finish(false,"Timeout");};
            EditorApplication.EnterPlaymode();
        }
        catch(Exception e){Finish(false,e.ToString());}
    }
    static void Changed(PlayModeStateChange state)
    {
        if(state==PlayModeStateChange.EnteredPlayMode && SessionState.GetBool("StageHealthBarValidation",false))
            new GameObject("Health HUD validation").AddComponent<StageHealthBarValidationRunner>();
    }
    static void Log(string message,string stack,LogType type)
    {
        if(type!=LogType.Error && type!=LogType.Exception && type!=LogType.Assert)return;
        if(message.StartsWith("Curl error 42:") || (message.StartsWith("ArgumentOutOfRangeException") && stack.Contains("UnityEditor.Search")))return;
        Finish(false,message+"\n"+stack);
    }
    public static void Check(bool value,string detail){if(!value)throw new Exception(detail);}
    public static void Finish(bool pass,string details)
    {
        if(finished)return;finished=true;SessionState.SetBool("StageHealthBarValidation",false);
        Application.logMessageReceived-=Log;
        Debug.Log((pass?"HEALTH_HUD_VALIDATION_PASS: ":"HEALTH_HUD_VALIDATION_FAIL: ")+details);
        EditorApplication.Exit(pass?0:1);
    }
}

public class StageHealthBarValidationRunner:MonoBehaviour
{
    static void Check(bool value,string detail)=>StageHealthBarValidation.Check(value,detail);
    IEnumerator Start()
    {
        DontDestroyOnLoad(gameObject);Application.runInBackground=true;
        var test=Test();
        while(true)
        {
            object current;
            try{if(!test.MoveNext())yield break;current=test.Current;}
            catch(Exception e){StageHealthBarValidation.Finish(false,e.ToString());yield break;}
            yield return current;
        }
    }
    IEnumerator Test()
    {
        yield return null;
        var hud=FindObjectsByType<StageHealthBar>().Single();
        var health=FindObjectsByType<PlayerHealthFunctionality>().Single();
        var camera=Camera.main;var follow=camera.GetComponent<CameraFollow>();
        follow.SetTarget(health.transform,true);
        yield return null;
        Check(health.MaxHealth==100 && health.NormalizedHealth==1,"Actual player health API");
        var bar=hud.transform.Find("Stage health HUD (generated)/Player health");
        var fill=bar.Find("Empty health track/Health fill").GetComponent<Image>();
        Check(fill.rectTransform.anchorMax.x==1,"Full health fills entire inner track");
        Check(bar.GetComponentsInChildren<Image>().All(i=>!i.raycastTarget),"HUD never blocks pointer input");
        Check(bar.GetComponentInParent<Canvas>().sortingOrder==32765,"HUD above stage and below Game Over/transition");
        var frame=bar.Find("Health frame").GetComponent<Image>();
        Check(frame.sprite.rect.size==new Vector2(2116,373),"Transparent source padding trimmed at runtime");
        health.TakeDamage(25);
        yield return null;
        Check(fill.rectTransform.anchorMax.x>.75f && fill.rectTransform.anchorMax.x<1,"Damage fill eases toward target");
        health.TakeDamage(25);Check(health.CurrentHealth==75,"Invulnerability does not reduce UI health");
        yield return new WaitForSecondsRealtime(.7f);
        Check(Mathf.Abs(fill.rectTransform.anchorMax.x-.75f)<.002f,"75 percent health");
        Capture(hud,camera,"health-hud-75.png");
        Check(health.CurrentHealth==75,"Player health still matches UI");
        yield return new WaitForSecondsRealtime(.5f);
        health.TakeDamage(50);
        yield return new WaitForSecondsRealtime(.7f);
        Check(health.CurrentHealth==25 && Mathf.Abs(fill.rectTransform.anchorMax.x-.25f)<.002f,"25 percent health");
        Check(fill.color.r>fill.color.g,"Low health warm color");
        Capture(hud,camera,"health-hud-25.png");

        var alternate=new GameObject("Alternate followed player").AddComponent<PlayerHealthFunctionality>();
        alternate.TakeDamage(40);follow.SetTarget(alternate.transform);
        yield return null;
        yield return null;
        Check(Mathf.Abs(fill.rectTransform.anchorMax.x-.6f)<.002f,"Camera-followed player's health, not an arbitrary co-op player");
        follow.SetTarget(health.transform);
        yield return null;
        yield return null;
        Check(Mathf.Abs(fill.rectTransform.anchorMax.x-.25f)<.002f,"Rebind original followed player");
        Destroy(alternate.gameObject);
        hud.enabled=false;hud.enabled=true;
        yield return null;
        Check(hud.transform.Cast<Transform>().Count(t=>t.name=="Stage health HUD (generated)" && t.gameObject.activeSelf)==1,"No duplicate HUD after rebuild");
        fill=hud.transform.Find("Stage health HUD (generated)/Player health/Empty health track/Health fill").GetComponent<Image>();
        yield return new WaitForSecondsRealtime(.5f);
        health.TakeDamage(1000);
        Check(health.CurrentHealth==0 && Time.timeScale==0,"Player death triggered");
        yield return new WaitForSecondsRealtime(.8f);
        Check(fill.rectTransform.anchorMax.x==0,"Health empty even while Game Over pauses gameplay");
        SceneManager.LoadScene(GameFlow.MainMenuScenePath);
        yield return null;
        yield return null;
        Check(!FindObjectsByType<StageHealthBar>().Any() && !GameObject.Find("Stage health HUD (generated)"),"HUD absent in MainMenu and scene cleanup");
        Check(Time.timeScale==1,"Death pause restored on exit");
        StageHealthBarValidation.Finish(true,"whole pixel sprite; five responsive layouts; 100/75/25/0 health; eased fill, low-health color, camera target binding, no pointer blocking/duplicates, Game Over pause and MainMenu cleanup");
    }
    void Capture(StageHealthBar hud,Camera camera,string file)
    {
        var canvas=hud.GetComponent<Canvas>();var oldMode=canvas.renderMode;var oldCamera=canvas.worldCamera;float oldPlane=canvas.planeDistance;
        var target=new RenderTexture(1920,1080,24);var oldTarget=camera.targetTexture;
        camera.targetTexture=target;canvas.renderMode=RenderMode.ScreenSpaceCamera;canvas.worldCamera=camera;canvas.planeDistance=1;
        Canvas.ForceUpdateCanvases();typeof(StageHealthBar).GetMethod("LateUpdate",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(hud,null);Canvas.ForceUpdateCanvases();camera.Render();
        var previous=RenderTexture.active;RenderTexture.active=target;
        var image=new Texture2D(1920,1080,TextureFormat.RGB24,false);image.ReadPixels(new Rect(0,0,1920,1080),0,0);image.Apply();
        System.IO.File.WriteAllBytes(System.IO.Path.Combine(Application.dataPath,"../"+file),image.EncodeToPNG());
        RenderTexture.active=previous;canvas.renderMode=oldMode;canvas.worldCamera=oldCamera;canvas.planeDistance=oldPlane;camera.targetTexture=oldTarget;
        Destroy(image);target.Release();Destroy(target);
    }
}
