using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HorsingAround.Networking;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;

[InitializeOnLoad]
public static class CoopReviveValidation
{
    static CoopReviveValidation(){EditorApplication.playModeStateChanged+=s=>{
        if(s==PlayModeStateChange.EnteredPlayMode&&SessionState.GetBool("ReviveReview",false))
        {SessionState.SetBool("ReviveReview",false);new GameObject("Coop revive review").AddComponent<CoopReviveRunner>();}
    };}
    public static void Host()=>Begin(true);
    public static void Guest()=>Begin(false);
    static void Begin(bool host)
    {
        if(!Application.dataPath.Contains("LCNC-MergeVerification-"))throw new Exception("Owned clone only");
        SessionState.SetBool("ReviveReview",true);SessionState.SetBool("ReviveHost",host);
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);EditorSceneManager.playModeStartScene=null;EditorApplication.EnterPlaymode();
    }
}
[DefaultExecutionOrder(-500)]
public sealed class CoopReviveRunner:MonoBehaviour
{
    const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
    string folder;bool host,pressE;Keyboard keyboard;NetworkManager manager;NetworkEntity one,two;float nextDiagnostic;int holds;
    string Own=>host?"host":"guest";
    void Check(bool success,string detail){if(!success)throw new Exception(detail);Debug.Log("COOP_REVIVE_CHECK: "+detail);}
    void Write(string name)=>File.WriteAllText(Path.Combine(folder,name+".txt"),"ready");
    IEnumerator Until(Func<bool> done,string detail,float seconds=90)
    {double end=Time.realtimeSinceStartupAsDouble+seconds;while(!done()&&Time.realtimeSinceStartupAsDouble<end)yield return null;Check(done(),detail);}
    IEnumerator Barrier(string label)
    {Write(Own+label);yield return Until(()=>File.Exists(Path.Combine(folder,(host?"guest":"host")+label+".txt")),label);}
    void SetE(bool held){pressE=held;InputSystem.QueueStateEvent(keyboard,held?new KeyboardState(Key.E):new KeyboardState());InputSystem.Update();keyboard.MakeCurrent();}
    void Update()
    {
        if(keyboard!=null&&pressE){InputSystem.QueueStateEvent(keyboard,new KeyboardState(Key.E));InputSystem.Update();keyboard.MakeCurrent();}
        if(two&&two.State.Downed&&Time.unscaledTime>=nextDiagnostic)
        {
            nextDiagnostic=Time.unscaledTime+.5f;var rescue=two.GetComponent<CoopRevive>();
            var helper=(NetworkEntity)typeof(CoopRevive).GetField("rescuer",Private).GetValue(rescue);
            bool valid=helper&&(bool)typeof(CoopRevive).GetMethod("CanHelp",Private).Invoke(rescue,new object[]{helper,two});
            Debug.Log("COOP_REVIVE_DIAG: "+Own+" key="+(Keyboard.current!=null&&Keyboard.current.eKey.isPressed)+" sent="+typeof(CoopRevive).GetField("sentHold",Private).GetValue(rescue)+" holds="+holds+" helper="+(bool)helper+" valid="+valid+" progress="+rescue.Progress+" replicaProgress="+two.State.ReviveProgress+" remaining="+rescue.RemainingSeconds+" life="+two.State.LifeVersion);
        }
    }
    IEnumerator Start()
    {
        DontDestroyOnLoad(gameObject);AudioListener.volume=0;
        var args=Environment.GetCommandLineArgs();folder=args[Array.IndexOf(args,"-coopTestDirectory")+1];host=SessionState.GetBool("ReviveHost",false);
        InputSystem.settings.backgroundBehavior=InputSettings.BackgroundBehavior.IgnoreFocus;
        InputSystem.settings.editorInputBehaviorInPlayMode=InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
        keyboard=InputSystem.AddDevice<Keyboard>();keyboard.MakeCurrent();
        var stack=new Stack<IEnumerator>();stack.Push(Test());
        while(stack.Count>0)
        {
            object step;
            try{var test=stack.Peek();if(!test.MoveNext()){stack.Pop();continue;}step=test.Current;if(step is IEnumerator nested){stack.Push(nested);continue;}}
            catch(Exception e){Debug.LogError("COOP_REVIVE_FAIL: "+e);EditorApplication.Exit(1);yield break;}
            yield return step;
        }
        InputSystem.RemoveDevice(keyboard);Debug.Log("COOP_REVIVE_PASS: "+Own+" interrupted hold, two-way revival, expiry, unrescuable death, teammate lobby return and shared defeat");EditorApplication.Exit(0);
    }
    IEnumerator Test()
    {
        yield return SceneManager.LoadSceneAsync(GameFlow.MainMenuScenePath);
        Write(Own+"-booted");
        yield return Until(()=>File.Exists(Path.Combine(folder,(host?"guest":"host")+"-booted.txt")),"Both revive test processes loaded",600);
        var peer=FindFirstObjectByType<P2PSession>();
        if(host)
        {
            var offer=peer.CreateOffer();while(!offer.IsCompleted)yield return null;File.WriteAllText(Path.Combine(folder,"offer.txt"),offer.GetAwaiter().GetResult());
            yield return Until(()=>File.Exists(Path.Combine(folder,"answer.txt")),"answer");
            var accept=peer.AcceptAnswer(File.ReadAllText(Path.Combine(folder,"answer.txt")));while(!accept.IsCompleted)yield return null;accept.GetAwaiter().GetResult();
        }
        else
        {
            yield return Until(()=>File.Exists(Path.Combine(folder,"offer.txt")),"offer");
            var answer=peer.AcceptOffer(File.ReadAllText(Path.Combine(folder,"offer.txt")));while(!answer.IsCompleted)yield return null;File.WriteAllText(Path.Combine(folder,"answer.txt"),answer.GetAwaiter().GetResult());
        }
        yield return Until(()=>NetworkManager.Instance&&NetworkManager.Instance.Lobby.CanReady,"connected lobby");manager=NetworkManager.Instance;manager.Lobby.ReadyUp();
        yield return Until(()=>manager.IsRunning&&manager.LocalPlayer,"running");
        var map=FindFirstObjectByType<MapGenerationLogic>();
        var population=map.GetComponent<Stage1EnemyPlacement>();var mapSettings=new SerializedObject(map);
        int soloRequested=mapSettings.FindProperty("mapSize").intValue*mapSettings.FindProperty("mapSize").intValue/mapSettings.FindProperty("tilesPerEnemyGroup").intValue*mapSettings.FindProperty("enemiesPerTileGroup").intValue;
        var placementSettings=new SerializedObject(population);int roomMinimum=map.SpecialRoomRoots.Count*placementSettings.FindProperty("enemiesPerItemRoom").intValue;
        int soloTarget=Mathf.Max(soloRequested,roomMinimum+Mathf.CeilToInt(soloRequested*placementSettings.FindProperty("minimumRoamingShare").floatValue));
        int fixedEnemies=(int)typeof(MapGenerationLogic).GetProperty("FixedEnemyCount",Private).GetValue(map);
        Check(population.TargetPopulation+fixedEnemies==Mathf.CeilToInt((soloTarget+fixedEnemies)*1.5f),"Co-op enemy target is 1.5x complete solo population including authored guards, exactly once");
        int registered=manager.Entities.Values.Count(e=>e&&e.Target.Kind==NetworkTargetKind.Enemy&&!e.State.Boss);
        Check(population.SpawnedEnemyCount==population.TargetPopulation,$"All co-op enemy slots filled: generated={population.SpawnedEnemyCount}, registered={registered}, target={population.TargetPopulation}");
        Check(registered==population.TargetPopulation+fixedEnemies,"Every generated and authored regular enemy has a network entity");
        Check(FindFirstObjectByType<SlabMihailHealth>().NetworkMaxHealth==2250,"Mihail co-op HP is 2250 (1.5x)");
        one=manager.Entities[new NetworkTarget(NetworkTargetKind.Player,1)];two=manager.Entities[new NetworkTarget(NetworkTargetKind.Player,2)];
        var startingScale=two.transform.localScale;
        yield return Barrier("before-growth");
        two.GetComponent<ItemSystem>().Grow(1.05f);
        yield return Until(()=>Mathf.Abs(two.transform.localScale.x-startingScale.x*1.05f)<.0001f,"P2 growth converges to +5 percent on both peers exactly once",4);
        yield return new WaitForSecondsRealtime(.3f);
        Check(Mathf.Abs(two.transform.localScale.x-startingScale.x*1.05f)<.0001f,"Replica growth stays at the final owner scale");
        manager.Events.Subscribe(two.Target,m=>{if(m.Event==NetworkEventKind.ReviveHold)holds++;});
        foreach(var entity in manager.Entities.Values.Where(e=>e&&e.Target.Kind==NetworkTargetKind.Enemy))
        {
            if(entity.TryGetComponent<Stage1EnemyWorkPost>(out var post))post.enabled=false;
            foreach(var behaviour in entity.GetComponents<MonoBehaviour>())
                if(behaviour is EnemyNavigationAgent||behaviour.GetType().Name.EndsWith("Movement")||behaviour.GetType().Name.EndsWith("Attack"))
                {behaviour.StopAllCoroutines();behaviour.enabled=false;}
            if(entity.TryGetComponent<Rigidbody2D>(out var body))body.linearVelocity=Vector2.zero;
        }
        manager.LocalPlayer.GetComponent<PlayerHealthFunctionality>().ApplyNetworkHealth(100,100);
        yield return Until(()=>!SceneTransition.IsTransitioning&&!GameplayInputGate.IsBlocked,"Stage intro releases controls before testing Help");
        var guide=FindFirstObjectByType<PaperHelpMenu>();Check(guide,"Persistent Help available in co-op");guide.Open();
        yield return new WaitForSecondsRealtime(.8f);
        Check(PaperHelpMenu.IsOpen&&!guide.OwnsPause&&Time.timeScale==1&&GameplayInputGate.IsBlocked,"Help blocks only local controls, co-op simulation continues");
        guide.Close();yield return Until(()=>!PaperHelpMenu.IsOpen,"Co-op Help exit finishes",3);Check(!GameplayInputGate.IsBlocked&&Time.timeScale==1,"Co-op Help releases controls");
        yield return new WaitForSecondsRealtime(1.7f);yield return Barrier("prepared");
        if(host)two.GetComponent<PlayerHealthFunctionality>().TakeDamage(1000,true);
        yield return Until(()=>two.State.Downed,"P2 down converges");yield return new WaitForSecondsRealtime(1);
        var deathEnds=((PlayerAnimator.DirectionFrames[])typeof(PlayerAnimator).GetField("directions",Private).GetValue(two.GetComponent<PlayerAnimator>()))
            .Where(d=>d.death!=null&&d.death.Length>0).Select(d=>d.death.Last()).ToArray();
        yield return Until(()=>deathEnds.Contains(two.GetComponent<PlayerAnimator>().Renderer.sprite),"Local and replicated avatars settle in the downed death pose",5);
        var renderer=two.GetComponent<PlayerAnimator>().Renderer;var properties=new MaterialPropertyBlock();renderer.GetPropertyBlock(properties);
        Check(properties.GetTexture("_MainTex")==renderer.sprite.texture,"Downed renderer binds the death texture, not the suspended animator's idle texture");
        Check(!manager.Lobby.LocalInLobby,"down does not immediately leave stage");
        var view=FindObjectsByType<RevivePromptView>().Single(v=>v.Visibility>.99f);
        var label=view.GetComponentsInChildren<RescuePixelText>().Single(t=>t.name=="Title");
        Canvas.ForceUpdateCanvases();
        Check(label.Text==(host?"REVIVE":"DOWNED") && label.canvasRenderer.GetMesh().vertexCount>100,
            "Rescue title has actual block-letter geometry instead of a smooth fallback font");
        Check(PlayerMarkerMaterial(two).GetFloat("_Saturation")==0&&PlayerMarkerMaterial(one).GetFloat("_Saturation")==1,"Only the downed P2 minimap head is grayscale on both peers");
        Check(view.IsDownNotice==!host,"only the downed owner sees the countdown; teammate sees REVIVE");
        if(!host)Check(two.GetComponent<CoopRevive>().RemainingSeconds>25&&two.GetComponent<CoopRevive>().RemainingSeconds<=30,"30 second rescue window");
        var captures=Path.Combine(folder,"Captures");Directory.CreateDirectory(captures);CoopVisualCapture.Save(captures,"down-"+Own+".png");
        yield return Barrier("down-ui");
        if(host){SetE(true);yield return new WaitForSecondsRealtime(.8f);SetE(false);}
        else yield return new WaitForSecondsRealtime(.8f);
        yield return new WaitForSecondsRealtime(.6f);
        Check(two.State.Downed&&two.State.ReviveProgress<.05f,"released hold resets without reviving");yield return Barrier("interrupted");
        if(host)SetE(true);
        yield return Until(()=>two.GetComponent<PlayerHealthFunctionality>().CurrentHealth>0,"P2 revived",8);
        if(host)SetE(false);
        yield return Until(()=>!two.State.Recovering&&!two.State.Downed,"P2 rising finished",4);
        yield return null;
        Check(PlayerMarkerMaterial(two).GetFloat("_Saturation")==1,"Revived minimap head restores its colors");
        Check(two.GetComponent<PlayerHealthFunctionality>().CurrentHealth==40,"revive health 40 percent");
        if(!host)Check(two.GetComponent<Rigidbody2D>().simulated&&two.GetComponent<PlayerMovement>().enabled&&!two.GetComponent<PlayerAnimator>().IsDying,"reverse death restores controls and physics");
        yield return new WaitForSecondsRealtime(.4f);Check(FindObjectsByType<RevivePromptView>().All(v=>v.Visibility==0),"revive prompt fades away");
        yield return Barrier("p2-revived");
        if(host)one.GetComponent<PlayerHealthFunctionality>().TakeDamage(1000,true);
        yield return Until(()=>one.State.Downed,"P1 down converges");
        if(!host)SetE(true);
        yield return Until(()=>one.GetComponent<PlayerHealthFunctionality>().CurrentHealth>0,"P1 revived by guest",8);
        if(!host)SetE(false);
        yield return Until(()=>!one.State.Recovering&&!one.State.Downed,"P1 rising finished",4);
        yield return Barrier("p1-revived");
        if(!host)typeof(CoopRevive).GetField("downDuration",Private).SetValue(two.GetComponent<CoopRevive>(),3f);
        yield return new WaitForSecondsRealtime(2);yield return Barrier("before-expiry");
        if(host)two.GetComponent<PlayerHealthFunctionality>().TakeDamage(1000,true);
        yield return Until(()=>two.State.Downed,"second down");
        yield return Until(()=>manager.Lobby.State.IsPresent(NetworkPeer.Player2),"expired player returns to lobby",8);
        Check(host?!manager.Lobby.LocalInLobby:manager.Lobby.LocalInLobby,"survivor continues while expired player waits");
        yield return Until(()=>!SceneTransition.IsTransitioning,"return settled");yield return Barrier("expired");
        if(!host)
        {
            var ready=GameObject.Find("Ready Up Button").GetComponent<UnityEngine.UI.Button>();
            Check(!ready.interactable&&ready.targetGraphic.material.GetFloat("_Saturation")==0,"Waiting lobby Ready Up is disabled and grayscale");
        }
        if(host)
        {
            one.GetComponent<PlayerHealthFunctionality>().TakeDamage(1000,true);
            Check(manager.Lobby.LocalInLobby && !one.GetComponent<CoopRevive>().IsDowned,
                "The surviving player dies immediately when the only teammate is in the lobby");
        }
        yield return Until(()=>manager.Lobby.CanReady&&!SceneTransition.IsTransitioning,"both return without waiting thirty seconds",4);
        yield return Barrier("unrescuable-death");
        // Check the race in both roles: already downed, then teammate quits.
        for(uint patientId=1;patientId<=2;patientId++)
        {
            uint nextStage=manager.Stage+1; manager.Lobby.ReadyUp();
            yield return Until(()=>manager.Stage==nextStage&&manager.IsRunning&&!SceneTransition.IsTransitioning,"rematch starts");
            yield return new WaitForSecondsRealtime(2.5f);
            foreach(var enemy in manager.Entities.Values.Where(e=>e&&e.Target.Kind==NetworkTargetKind.Enemy))
                foreach(var behaviour in enemy.GetComponents<MonoBehaviour>())
                    if(behaviour is EnemyNavigationAgent||behaviour is Stage1EnemyWorkPost||behaviour.GetType().Name.EndsWith("Movement")||behaviour.GetType().Name.EndsWith("Attack"))
                    {behaviour.StopAllCoroutines();behaviour.enabled=false;}
            manager.LocalPlayer.GetComponent<PlayerHealthFunctionality>().ApplyNetworkHealth(100,100);
            var patient=manager.Entities[new NetworkTarget(NetworkTargetKind.Player,patientId)];
            yield return Barrier("before-quit-"+patientId);
            if(host)patient.GetComponent<PlayerHealthFunctionality>().TakeDamage(1000,true);
            yield return Until(()=>patient.State.Downed,"patient initially has a rescue window");
            yield return Barrier("down-before-quit-"+patientId);
            if((uint)manager.LocalPeer!=patientId)manager.Lobby.ReturnToLobby();
            yield return Until(()=>manager.Lobby.State.BothPresent,"downed player returns as soon as teammate enters lobby",2);
            if((uint)manager.LocalPeer==patientId)Check(!patient.GetComponent<CoopRevive>().IsDowned,"Down state cancelled without waiting for expiry");
            yield return Until(()=>!SceneTransition.IsTransitioning&&manager.Lobby.CanReady,"lobby UI settles");
            yield return new WaitForSecondsRealtime(.3f);
            Check(FindObjectsByType<RevivePromptView>().All(v=>v.Visibility==0),"No rescue prompt remains over the lobby");
            yield return Barrier("quit-finished-"+patientId);
        }
        // A live teammate preserves the rescue window; two downed players must
        // instead receive one host-authored loss, including simultaneous downs.
        for(int order=0;order<3;order++)
        {
            uint nextStage=manager.Stage+1;manager.Lobby.ReadyUp();
            yield return Until(()=>manager.Stage==nextStage&&manager.IsRunning&&!SceneTransition.IsTransitioning,"defeat rematch starts");
            foreach(var enemy in manager.Entities.Values.Where(e=>e&&e.Target.Kind==NetworkTargetKind.Enemy))
                foreach(var behaviour in enemy.GetComponents<MonoBehaviour>())
                    if(behaviour is EnemyNavigationAgent||behaviour is Stage1EnemyWorkPost||behaviour.GetType().Name.EndsWith("Movement")||behaviour.GetType().Name.EndsWith("Attack"))
                    {behaviour.StopAllCoroutines();behaviour.enabled=false;}
            yield return Until(()=>!GameplayInputGate.IsBlocked,"defeat fixture intro completes");
            manager.LocalPlayer.GetComponent<PlayerHealthFunctionality>().ApplyNetworkHealth(100,100);
            yield return Barrier("defeat-prepared-"+order);
            uint first=order==1?2u:1u;
            if(order<2)
            {
                if((uint)manager.LocalPeer==first)manager.LocalPlayer.GetComponent<PlayerHealthFunctionality>().TakeDamage(1000,true);
                yield return Until(()=>manager.Entities[new NetworkTarget(NetworkTargetKind.Player,first)].State.Downed,"first down converges");
                yield return new WaitForSecondsRealtime(.25f);
                Check(!manager.ApplyingOutcome&&!PlayerDeathSequence.IsPlaying&&!manager.Lobby.LocalInLobby,"One downed player can still be rescued");
                yield return Barrier("defeat-first-down-"+order);
            }
            if(order==2||(uint)manager.LocalPeer!=first)manager.LocalPlayer.GetComponent<PlayerHealthFunctionality>().TakeDamage(1000,true);
            yield return Until(()=>manager.ApplyingOutcome&&PlayerDeathSequence.IsPlaying,"Both down triggers shared Game Over without waiting thirty seconds",2);
            Check(!PlayerDeathSequence.IsWinning,"Both peers receive a loss, not a victory");
            Check(manager.LocalPlayer.GetComponent<CoopRevive>().RemainingSeconds>20,"Game Over begins before the rescue timer expires");
            yield return new WaitForSecondsRealtime(.3f);
            Check(FindObjectsByType<RevivePromptView>().All(v=>v.Visibility==0),"Down and revive prompts disappear during Game Over");
            yield return Until(()=>manager.Lobby.CanReady&&!SceneTransition.IsTransitioning,"Both return to a usable lobby after Game Over",8);
            Check(!GameplayInputGate.IsBlocked&&!PlayerDeathSequence.IsPlaying,"Game Over releases local input and presentation locks");
            yield return Barrier("defeat-finished-"+order);
        }
        if(!host)manager.Lobby.Leave();
        yield return Until(()=>!NetworkManager.Instance,"session closes");
        yield return Until(()=>SceneManager.GetActiveScene().path==GameFlow.MainMenuScenePath&&!SceneManager.GetSceneByPath(GameFlow.FirstStageScenePath).isLoaded,"menu cleanup");
        yield return Until(()=>FindObjectsByType<RevivePromptView>().Length==0,"no orphan rescue UI after asynchronous unload",3);yield return Barrier("done");
        File.WriteAllText(Path.Combine(folder,host?"offer.txt":"answer.txt"),"");
    }
    Material PlayerMarkerMaterial(NetworkEntity player)
    {
        var minimap=FindAnyObjectByType<MapMinimap>();
        var players=(List<PlayerHealthFunctionality>)typeof(MapMinimap).GetField("players",Private).GetValue(minimap);
        var markers=(List<RectTransform>)typeof(MapMinimap).GetField("playerMarkers",Private).GetValue(minimap);
        int index=players.IndexOf(player.GetComponent<PlayerHealthFunctionality>());
        Check(index>=0,"Player minimap marker exists");
        return markers[index].GetComponent<UnityEngine.UI.Image>().material;
    }
}
