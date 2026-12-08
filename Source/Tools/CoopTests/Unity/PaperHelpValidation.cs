using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

[InitializeOnLoad]
public static class PaperHelpValidation
{
    static PaperHelpValidation(){EditorApplication.playModeStateChanged+=s=>{
        if(s==PlayModeStateChange.EnteredPlayMode&&SessionState.GetBool("HelpReview",false))
        {SessionState.SetBool("HelpReview",false);new GameObject("Paper Help review").AddComponent<PaperHelpRunner>();}
    };}
    public static void Run()
    {
        if(!Application.dataPath.Contains("LCNC-MergeVerification-"))throw new Exception("Owned clone only");
        SessionState.SetBool("HelpReview",true);EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
        EditorSceneManager.playModeStartScene=null;EditorApplication.EnterPlaymode();
    }
}
public sealed class PaperHelpRunner:MonoBehaviour
{
    const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
    string captures;Keyboard keyboard;PaperHelpMenu help;
    static void Check(bool success,string detail){if(!success)throw new Exception(detail);Debug.Log("PAPER_HELP_CHECK: "+detail);}
    static T Get<T>(object value,string name)=>(T)value.GetType().GetField(name,Private).GetValue(value);
    IEnumerator Until(Func<bool> done,string detail,float seconds=30)
    {float end=Time.realtimeSinceStartup+seconds;while(!done()&&Time.realtimeSinceStartup<end)yield return null;Check(done(),detail);}
    IEnumerator FullyOpen()=>Until(()=>PaperHelpMenu.IsOpen&&Get<RectTransform>(help,"paper")&&Get<float>(help,"flight")>=1,"Paper entrance finished",10);
    IEnumerator Start()
    {
        DontDestroyOnLoad(gameObject);AudioListener.volume=0;
        var args=Environment.GetCommandLineArgs();int location=Array.IndexOf(args,"-coopTestDirectory");
        captures=location>=0?args[location+1]:Path.Combine(Path.GetDirectoryName(Application.dataPath),"ValidationCaptures");Directory.CreateDirectory(captures);
        InputSystem.settings.backgroundBehavior=InputSettings.BackgroundBehavior.IgnoreFocus;
        InputSystem.settings.editorInputBehaviorInPlayMode=InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
        keyboard=InputSystem.AddDevice<Keyboard>();keyboard.MakeCurrent();
        var stack=new Stack<IEnumerator>();stack.Push(Test());
        while(stack.Count>0)
        {
            object step;
            try{var test=stack.Peek();if(!test.MoveNext()){stack.Pop();continue;}step=test.Current;if(step is IEnumerator nested){stack.Push(nested);continue;}}
            catch(Exception e){Debug.LogError("PAPER_HELP_FAIL: "+e);EditorApplication.Exit(1);yield break;}
            yield return step;
        }
        InputSystem.RemoveDevice(keyboard);Debug.Log("PAPER_HELP_PASS: persistent icon, responsive paper, readable content, SP pause/input blocking, Escape, scene cleanup and real game-over return");EditorApplication.Exit(0);
    }
    void Key(KeyboardState state){InputSystem.QueueStateEvent(keyboard,state);keyboard.MakeCurrent();}
    IEnumerator Test()
    {
        CoopVisualCapture.SetResolution(1920,1080);
        yield return SceneManager.LoadSceneAsync(GameFlow.MainMenuScenePath);yield return new WaitForSecondsRealtime(1.7f);
        help=FindFirstObjectByType<PaperHelpMenu>();Check(help&&help.HelpButton,"Help resource bootstraps in MainMenu");
        yield return Until(()=>!SceneTransition.IsTransitioning&&help.HelpButton.interactable,"MainMenu entrance has released Help input");
        var icon=Get<RectTransform>(help,"icon");Check(icon.anchorMin==Vector2.zero&&icon.anchoredPosition.x>0&&icon.anchoredPosition.y>0,"Icon anchored bottom left, inset from edges");
        // Change only the slider's presentation; the test must not save a new
        // master volume into the user's shared Unity PlayerPrefs namespace.
        var volume=FindFirstObjectByType<MasterVolumeControl>();float savedVolume=volume.Slider.value;
        volume.Slider.SetValueWithoutNotify(.35f);yield return null;CoopVisualCapture.Save(captures,"volume-partial.png");volume.Slider.SetValueWithoutNotify(savedVolume);
        CoopVisualCapture.Save(captures,"menu.png");
        yield return null;
        yield return Until(()=>!SceneTransition.IsTransitioning&&help.HelpButton.interactable,"Help input settled after capture");
        help.HelpButton.onClick.Invoke();Check(PaperHelpMenu.IsOpen,"Help button opens the paper");yield return FullyOpen();
        Check(PaperHelpMenu.IsOpen&&!help.OwnsPause&&Time.timeScale==1,"Menu paper does not pause scene logic");
        SupplyBackdrop("menu.png");CoopVisualCapture.Save(captures,"help-menu.png");CheckPaper();
        Key(new KeyboardState(UnityEngine.InputSystem.Key.Escape));yield return null;Key(new KeyboardState());
        yield return Until(()=>!PaperHelpMenu.IsOpen,"Escape closes guide without quitting the game",3);
        Check(!GameplayInputGate.IsBlocked&&Time.timeScale==1,"Menu input restored");
        yield return SceneManager.LoadSceneAsync(GameFlow.FirstStageScenePath);yield return new WaitForSecondsRealtime(1.7f);
        var player=FindFirstObjectByType<PlayerHealthFunctionality>();
        foreach(var enemy in FindObjectsByType<EnemyNavigationAgent>())
        {
            if(enemy.TryGetComponent<Stage1EnemyWorkPost>(out var post))post.enabled=false;
            foreach(var b in enemy.GetComponents<MonoBehaviour>())if(b.GetType().Name.EndsWith("Attack")||b.GetType().Name.EndsWith("Movement")){b.StopAllCoroutines();b.enabled=false;}
            enemy.enabled=false;if(enemy.TryGetComponent<Rigidbody2D>(out var body))body.linearVelocity=Vector2.zero;
        }
        var pickup=Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Player/Scripts/ItemPickup/ItemsFolder/SpeedCola.prefab"),Vector3.one*1000,Quaternion.identity).GetComponent<ItemPickup>();
        Check(pickup.TryCollect(player.GetComponent<ItemSystem>())&&!pickup.TryCollect(player.GetComponent<ItemSystem>()),"Pickup succeeds once");
        var sounds=FindObjectsByType<ItemPickupSound>();Check(sounds.Length==1,"Exactly one pickup accent created");
        var sound=sounds[0].GetComponent<AudioSource>();Check(sound.clip&&sound.clip.name=="SpeedCola"&&sound.spatialBlend==0&&sound.volume>.35f&&sound.volume<.45f,"Correct local clip and calibrated mix");
        yield return new WaitForSecondsRealtime(1.7f);Check(FindObjectsByType<ItemPickupSound>().Length==0,"Pickup voice finishes and cleans up independently of pickup");
        CoopVisualCapture.Save(captures,"stage.png");help.Open();yield return FullyOpen();
        Check(PaperHelpMenu.IsOpen&&help.OwnsPause&&Time.timeScale==0,"Single-player guide pauses the world");
        Check(!player.GetComponent<PlayerAttack>().TryAttack(Vector2.right),"Attacks blocked under the paper");
        var position=player.transform.position;Key(new KeyboardState(UnityEngine.InputSystem.Key.D));yield return new WaitForSecondsRealtime(.2f);Key(new KeyboardState());
        Check(Vector3.Distance(position,player.transform.position)<.001f&&player.GetComponent<PlayerMovement>().MoveInput==Vector2.zero,"Movement input consumed while paused");
        CheckPaper();SupplyBackdrop("stage.png");CoopVisualCapture.Save(captures,"help-stage.png");
        CoopVisualCapture.SetResolution(960,540);yield return new WaitForSecondsRealtime(.3f);
        Canvas.ForceUpdateCanvases();typeof(PaperHelpMenu).GetMethod("FitPaper",Private).Invoke(help,null);
        var paper=Get<RectTransform>(help,"paper");var root=Get<RectTransform>(help,"root");var viewport=Get<RectTransform>(help,"viewport");
        Check(paper.rect.width*paper.localScale.x<=viewport.rect.width*.93f&&paper.rect.height*paper.localScale.y<=viewport.rect.height*.95f,"Small display fits the complete contract-style sheet");
        Check(!paper.GetComponentInParent<ScrollRect>(),"Help has no scrolling container");
        help.Close();yield return Until(()=>!PaperHelpMenu.IsOpen,"Close animation runs while game is paused",3);
        Check(Time.timeScale==1&&!GameplayInputGate.IsBlocked,"Single-player pause and input released");
        CoopVisualCapture.SetResolution(1920,1080);yield return new WaitForSecondsRealtime(.2f);
        help.Open();yield return FullyOpen();
        yield return SceneManager.LoadSceneAsync(GameFlow.MainMenuScenePath);yield return null;
        Check(!PaperHelpMenu.IsOpen&&!GameplayInputGate.IsBlocked&&Time.timeScale==1,"Scene change closes paper and releases its pause");
        Check(!Get<RenderTexture>(help,"capturedFrame")&&!Get<RenderTexture>(help,"softenedFrame"),"Captured frame buffers released");
        yield return SceneManager.LoadSceneAsync(GameFlow.FirstStageScenePath);yield return new WaitForSecondsRealtime(1.7f);
        player=FindFirstObjectByType<PlayerHealthFunctionality>();player.TakeDamage(100000,true);
        Check(!player.GetComponent<HorsingAround.Networking.CoopRevive>().IsDowned&&PlayerDeathSequence.IsPlaying,"Single-player death retains Game Over sequence");
        yield return Until(()=>SceneManager.GetActiveScene().path==GameFlow.MainMenuScenePath&&!PlayerDeathSequence.IsPlaying&&!SceneTransition.IsTransitioning,"Actual Game Over returns to MainMenu",15);
        yield return new WaitForSecondsRealtime(.5f);help.Open();yield return FullyOpen();
        Check(PaperHelpMenu.IsOpen&&Time.timeScale==1,"Help remains interactive after Game Over");help.Close();yield return new WaitForSecondsRealtime(.4f);
    }
    void CheckPaper()
    {
        var paper=Get<RectTransform>(help,"paper");Check(paper,"Paper has flown into view");
        var corners=new Vector3[4];paper.GetWorldCorners(corners);
        Debug.Log("PAPER_HELP_LAYOUT: root="+Get<RectTransform>(help,"root").rect+" paper="+paper.anchoredPosition+" scale="+paper.localScale+" corners="+string.Join(";",corners.Select(v=>v.ToString())));
        var texts=paper.GetComponentsInChildren<TextMeshProUGUI>();
        var overflow=new List<string>();
        foreach(var text in texts){text.ForceMeshUpdate();if(text.isTextOverflowing)overflow.Add(text.name+" (preferred "+text.GetPreferredValues(text.text,text.rectTransform.rect.width,0).y+", actual "+text.rectTransform.rect.height+")");}
        Check(overflow.Count==0,"All paper text fits: "+string.Join(", ",overflow));
        foreach(var title in new[]{"HELP","Movement","Attacks","Co-op rescue","Objective"})Check(texts.Any(t=>t.text==title),"Guide contains "+title);
    }
    void SupplyBackdrop(string file)
    {
        // The batch editor has no presented swapchain. Supply its manually
        // rendered frame to the same runtime blur path used in the real game.
        var texture=new Texture2D(2,2,TextureFormat.RGB24,false);texture.LoadImage(File.ReadAllBytes(Path.Combine(captures,file)));
        Graphics.Blit(texture,Get<RenderTexture>(help,"capturedFrame"));typeof(PaperHelpMenu).GetMethod("BuildBlur",Private).Invoke(help,null);
        Get<RawImage>(help,"backdrop").uvRect=Get<RawImage>(help,"softenedBackdrop").uvRect=new Rect(0,0,1,1);Destroy(texture);
    }
}
