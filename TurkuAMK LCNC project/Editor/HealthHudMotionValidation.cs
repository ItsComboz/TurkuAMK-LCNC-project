// Local validation: copy into Assets/Editor in an isolated project and run
// -executeMethod HealthHudMotionValidation.Run (without -batchmode for frame capture).
using System;
using System.Collections;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

[InitializeOnLoad]
public static class HealthHudMotionValidation
{
    static bool finished;
    static HealthHudMotionValidation(){EditorApplication.playModeStateChanged+=Changed;}
    public static void Run()
    {
        SessionState.SetBool("HealthHudMotionValidation",true);
        Application.logMessageReceived+=Log;
        double deadline=EditorApplication.timeSinceStartup+100;
        EditorApplication.update+=()=>{if(!finished && EditorApplication.timeSinceStartup>deadline)Finish(false,"Timeout");};
        EditorSceneManager.OpenScene(GameFlow.FirstStageScenePath);
        EditorSceneManager.playModeStartScene=AssetDatabase.LoadAssetAtPath<SceneAsset>(GameFlow.FirstStageScenePath);
        EditorWindow.GetWindow(typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView")).Focus();
        EditorApplication.EnterPlaymode();
    }
    static void Changed(PlayModeStateChange state)
    {
        if(state==PlayModeStateChange.EnteredPlayMode && SessionState.GetBool("HealthHudMotionValidation",false))
            new GameObject("HUD motion validation").AddComponent<HealthHudMotionRunner>();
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
        if(finished)return;finished=true;SessionState.SetBool("HealthHudMotionValidation",false);
        Application.logMessageReceived-=Log;
        Debug.Log((pass?"HEALTH_HUD_MOTION_PASS: ":"HEALTH_HUD_MOTION_FAIL: ")+details);
        EditorApplication.Exit(pass?0:1);
    }
}

public class HealthHudMotionRunner:MonoBehaviour
{
    static void Check(bool value,string detail)=>HealthHudMotionValidation.Check(value,detail);
    static RectTransform Bar(StageHealthBar hud)=>hud.transform.Cast<Transform>().Single(t=>t.name=="Stage health HUD (generated)" && t.gameObject.activeSelf).Find("Player health") as RectTransform;
    IEnumerator Start()
    {
        DontDestroyOnLoad(gameObject);Application.runInBackground=true;
        var test=Test();
        while(true)
        {
            object current;
            try{if(!test.MoveNext())yield break;current=test.Current;}
            catch(Exception e){HealthHudMotionValidation.Finish(false,e.ToString());yield break;}
            yield return current;
        }
    }
    IEnumerator Test()
    {
        var hud=FindObjectsByType<StageHealthBar>().Single();
        hud.enabled=false;hud.enabled=true;
        var bar=Bar(hud);var opacity=bar.GetComponent<CanvasGroup>();
        Check(bar.anchoredPosition.y>0 && opacity.alpha<.5f,"Starts above top edge y="+bar.anchoredPosition.y+", opacity="+opacity.alpha);
        yield return new WaitForSecondsRealtime(.2f);
        Check(opacity.alpha>0 && opacity.alpha<1,"Smooth entrance opacity");
        yield return new WaitForSecondsRealtime(.45f);
        Check(Mathf.Abs(bar.anchoredPosition.y+32)<.1f && opacity.alpha==1,"Settles at padded top-left position");
        var health=FindObjectsByType<PlayerHealthFunctionality>().Single();health.TakeDamage(25);
        yield return new WaitForSecondsRealtime(.5f);
        var fill=bar.Find("Empty health track/Health fill").GetComponent<UnityEngine.UI.Image>();
        Check(Mathf.Abs(fill.rectTransform.anchorMax.x-.75f)<.002f,"Health updates after intro");
        var shader=AssetDatabase.LoadAssetAtPath<Shader>("Assets/MainGameScripts/SceneTransitionBlur.shader");
        Check(SceneTransition.LoadScene(GameFlow.MainMenuScenePath,shader),"Start actual outgoing transition");
        float startY=bar.anchoredPosition.y;
        yield return new WaitForSecondsRealtime(.1f);
        Check(hud && SceneManager.GetActiveScene().path==GameFlow.FirstStageScenePath,"Old scene stays alive for exit animation");
        Check(bar.anchoredPosition.y>startY && opacity.alpha>0 && opacity.alpha<1,"Slides and fades upward during exit");
        bool hiddenBeforeUnload=false;
        double timeout=Time.unscaledTimeAsDouble+15;
        while((SceneManager.GetActiveScene().path!=GameFlow.MainMenuScenePath || SceneTransition.IsTransitioning) && Time.unscaledTimeAsDouble<timeout)
        {
            if(hud && hud.IsHidden){Check(bar.anchoredPosition.y-bar.rect.height>0,"Entire bar clears screen top");hiddenBeforeUnload=true;}
            yield return null;
        }
        Check(hiddenBeforeUnload && SceneManager.GetActiveScene().path==GameFlow.MainMenuScenePath && !SceneTransition.IsTransitioning,"Exit finishes before full blur/dissolve to menu");
        Check(!FindObjectsByType<StageHealthBar>().Any(),"Menu has no health HUD");

        FindObjectsByType<GameFlow>().Single().StartSinglePlayer();
        timeout=Time.unscaledTimeAsDouble+15;
        while(SceneManager.GetActiveScene().path!=GameFlow.FirstStageScenePath && Time.unscaledTimeAsDouble<timeout)yield return null;
        Check(SceneManager.GetActiveScene().path==GameFlow.FirstStageScenePath,"Actual incoming stage activation");
        hud=FindObjectsByType<StageHealthBar>().Single();bar=Bar(hud);opacity=bar.GetComponent<CanvasGroup>();
        bool covered=false;
        while(SceneTransition.IsTransitioning && Time.unscaledTimeAsDouble<timeout)
        {
            Check(hud.IsHidden && opacity.alpha==0 && bar.anchoredPosition.y>0,"Incoming HUD waits until scene dissolve ends");
            covered=true;yield return null;
        }
        Check(covered && !SceneTransition.IsTransitioning,"Incoming dissolve observed");
        yield return new WaitForSecondsRealtime(.2f);
        Check(opacity.alpha>0 && opacity.alpha<1,"Incoming stage HUD slides in after dissolve");
        yield return new WaitForSecondsRealtime(.45f);
        Check(opacity.alpha==1 && Mathf.Abs(bar.anchoredPosition.y+32)<.1f,"Incoming HUD settles");
        health=FindObjectsByType<PlayerHealthFunctionality>().Single();health.TakeDamage(1000);
        Check(PlayerDeathSequence.IsPlaying && Time.timeScale==0,"Death pauses gameplay");
        float deathY=bar.anchoredPosition.y;
        yield return new WaitForSecondsRealtime(.12f);
        Check(bar.anchoredPosition.y>deathY && opacity.alpha<1,"HUD exit still animates during paused Game Over");
        yield return new WaitForSecondsRealtime(.25f);
        Check(hud.IsHidden && opacity.alpha==0,"Game Over hides HUD completely");
        timeout=Time.unscaledTimeAsDouble+12;
        while((SceneManager.GetActiveScene().path!=GameFlow.MainMenuScenePath || SceneTransition.IsTransitioning) && Time.unscaledTimeAsDouble<timeout)yield return null;
        Check(SceneManager.GetActiveScene().path==GameFlow.MainMenuScenePath && !SceneTransition.IsTransitioning && Time.timeScale==1,"Existing five-second death return still completes");
        HealthHudMotionValidation.Finish(true,"top-edge slide and fade in/out, padded final placement, health fill, outgoing HUD clears before snapshot, actual Stage1/Menu transitions, incoming dissolve wait, Game Over exit while paused and five-second return");
    }
}
