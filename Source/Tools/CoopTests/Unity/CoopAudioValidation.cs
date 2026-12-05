using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HorsingAround.Networking;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

[InitializeOnLoad]
public static class CoopAudioValidation
{
    static CoopAudioValidation(){EditorApplication.playModeStateChanged+=s=>{
        if(s==PlayModeStateChange.EnteredPlayMode&&SessionState.GetBool("CoopAudioReview",false))
        {SessionState.SetBool("CoopAudioReview",false);new GameObject("Coop audio review").AddComponent<CoopAudioRunner>();}
    };}
    public static void Host()=>Begin(true);
    public static void Guest()=>Begin(false);
    static void Begin(bool host)
    {
        if(!Application.dataPath.Contains("LCNC-MergeVerification-"))throw new Exception("Owned clone only");
        SessionState.SetBool("CoopAudioReview",true);SessionState.SetBool("CoopAudioHost",host);
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);EditorSceneManager.playModeStartScene=null;EditorApplication.EnterPlaymode();
    }
}
public sealed class CoopAudioRunner:MonoBehaviour
{
    string folder;bool host;NetworkManager manager;int swings,flights,bossCues;bool heardPartner,heardFlight,heardNail,heardMud;NetworkTarget remoteFlight;
    string Own=>host?"host":"guest";
    static void Check(bool success,string detail){if(!success)throw new Exception(detail);Debug.Log("COOP_AUDIO_CHECK: "+detail);}
    void Write(string name)=>File.WriteAllText(Path.Combine(folder,name+".txt"),"ready");
    IEnumerator Until(Func<bool> done,string detail,float seconds=90)
    {double end=Time.realtimeSinceStartupAsDouble+seconds;while(!done()&&Time.realtimeSinceStartupAsDouble<end)yield return null;Check(done(),detail);}
    IEnumerator Barrier(string label)
    {Write(Own+label);yield return Until(()=>File.Exists(Path.Combine(folder,(host?"guest":"host")+label+".txt")),label);}
    bool HasVoice(AudioClip clip,GameAudioBus bus)=>FindObjectsByType<AudioSource>().Any(s=>s.clip==clip&&s.outputAudioMixerGroup==GameAudio.Settings.Find(bus).group&&s.isPlaying&&!s.mute);
    void FreezeEnemies()
    {
        foreach(var entity in manager.Entities.Values.Where(e=>e&&e.Target.Kind==NetworkTargetKind.Enemy))
        {
            foreach(var b in entity.GetComponents<MonoBehaviour>())if(b is Stage1EnemyWorkPost||b is EnemyNavigationAgent||b.GetType().Name.EndsWith("Attack")||b.GetType().Name.EndsWith("Movement")){b.StopAllCoroutines();b.enabled=false;}
            if(entity.TryGetComponent<Rigidbody2D>(out var body))body.linearVelocity=Vector2.zero;
        }
    }
    IEnumerator Start()
    {
        DontDestroyOnLoad(gameObject);AudioListener.volume=0;
        var args=Environment.GetCommandLineArgs();folder=args[Array.IndexOf(args,"-coopTestDirectory")+1];host=SessionState.GetBool("CoopAudioHost",false);
        var stack=new Stack<IEnumerator>();stack.Push(Test());
        while(stack.Count>0)
        {
            object step;
            try{var test=stack.Peek();if(!test.MoveNext()){stack.Pop();continue;}step=test.Current;if(step is IEnumerator nested){stack.Push(nested);continue;}}
            catch(Exception e){Debug.LogError("COOP_AUDIO_FAIL: "+e);EditorApplication.Exit(1);yield break;}
            yield return step;
        }
        Debug.Log("COOP_AUDIO_PASS: "+Own+" real WebRTC player/flight cues, follower cleanup, host-in-lobby boss cues and permanent post-death music silence");EditorApplication.Exit(0);
    }
    IEnumerator Test()
    {
        yield return SceneManager.LoadSceneAsync(GameFlow.MainMenuScenePath);
        Write(Own+"-booted");
        yield return Until(()=>File.Exists(Path.Combine(folder,(host?"guest":"host")+"-booted.txt")),"Both audio test processes loaded",300);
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
        yield return Until(()=>manager.IsRunning&&manager.LocalPlayer,"running");FreezeEnemies();
        var stage=FindFirstObjectByType<StagePresentation>();yield return Until(()=>stage.MusicReady,"stage music ready");
        foreach(var config in new[]{
            ("Assets/Player/Scripts/ItemPickup/ItemsFolder/ItemProjectiles/FireBall.prefab",.055f),
            ("Assets/Player/Scripts/ItemPickup/ItemsFolder/ItemProjectiles/NailProjectile.prefab",.022f),
            ("Assets/Player/Scripts/ItemPickup/ItemsFolder/ItemProjectiles/MudProjectile.prefab",.2f),
            ("Assets/Stage1/SlabMihail/SlabMihailConcreteSludge.prefab",.05f)})
        {
            var sound=AssetDatabase.LoadAssetAtPath<GameObject>(config.Item1).GetComponent<ProjectileFlightSound>();
            Check(sound&&Mathf.Abs(new SerializedObject(sound).FindProperty("volume").floatValue-config.Item2)<.00001f,"Flight cue has the reduced Inspector gain: "+config.Item1);
        }
        var other=new NetworkTarget(NetworkTargetKind.Player,(uint)manager.RemotePeer);
        manager.Events.Subscribe(other,m=>{
            if(m.Event!=NetworkEventKind.AudioCue)return;
            var cue=JsonUtility.FromJson<NetworkSound>(m.Payload);var clip=manager.Catalog.Audio(cue.Clip);
            if(cue.Bus==(int)GameAudioBus.Player){swings++;heardPartner|=HasVoice(clip,GameAudioBus.Partner);}
            if(cue.Bus==(int)GameAudioBus.PlayerProjectile){flights++;remoteFlight=cue.Follower;heardFlight|=HasVoice(clip,GameAudioBus.WorldProjectile);}
        });
        yield return Barrier("ready");
        Check(manager.LocalPlayer.GetComponent<PlayerAttack>().TryAttack(Vector2.right),"Real local hammer attack starts");
        yield return Until(()=>swings>0,"Remote swing cue received",5);
        Check(heardPartner,"Remote swing is actually playing on the quieter Partner bus");yield return Barrier("swing");
        yield return new WaitForSecondsRealtime(.8f);
        var player=manager.LocalPlayer;var projectile=Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Player/Scripts/ItemPickup/ItemsFolder/ItemProjectiles/FireBall.prefab"));
        SceneManager.MoveGameObjectToScene(projectile,player.gameObject.scene);projectile.transform.position=player.transform.position+Vector3.down*2;
        foreach(var collider in projectile.GetComponents<Collider2D>())collider.enabled=false;
        projectile.GetComponent<ItemProjectile>().Initialize(Vector2.right,1,1,0,1,0,null,0,1,0,null,player.GetComponent<ItemSystem>());
        yield return Until(()=>flights>0,"Remote flight cue received",5);
        Check(remoteFlight.Kind==NetworkTargetKind.Projectile&&manager.Entities.ContainsKey(remoteFlight)&&heardFlight,"Flight cue follows the registered replica and uses WorldProjectile bus");
        yield return Barrier("flight");Destroy(projectile);
        yield return Until(()=>!manager.Entities.ContainsKey(remoteFlight),"Replica projectile despawned",5);yield return new WaitForSecondsRealtime(.25f);
        Check(GameAudio.ActiveVoiceCount==0,"Destroyed local and remote projectiles leave no orphan flight voice");
        var boss=FindFirstObjectByType<SlabMihailHealth>();var music=boss.GetComponent<SlabMihailMusic>();
        var data=new SerializedObject(boss);data.FindProperty("victory").FindPropertyRelative("clearDelay").floatValue=99;data.ApplyModifiedPropertiesWithoutUndo();
        player.transform.position=boss.transform.position+Vector3.left*3;player.GetComponent<Rigidbody2D>().position=player.transform.position;
        yield return new WaitForSecondsRealtime(.6f);yield return Barrier("boss-ready");
        if(host)boss.TakeItemDamage(1,player.transform.position,false);
        yield return Until(()=>music.Blend>.99f&&music.BossSource.isPlaying,"Combat proximity crossfades to the boss loop on both peers",5);
        manager.Events.Subscribe(boss.GetComponent<NetworkEntity>().Target,m=>{if(m.Event==NetworkEventKind.AudioCue)bossCues++;});
        if(host)manager.Lobby.ReturnToLobby();
        yield return Until(()=>manager.Lobby.State.IsPresent(NetworkPeer.Player1)&&!SceneTransition.IsTransitioning,"Host has returned to lobby while guest remains in stage");
        yield return Barrier("host-in-lobby");
        var nail=FindFirstObjectByType<NailGunnerAttack>();var nailClip=AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Player/Audio/Projectiles/NailFlight.mp3");
        var mudClip=AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Player/Audio/Projectiles/MudFlight.mp3");
        bool ValidFlight(NetworkMessage message,AudioClip expected,float limit)
        {
            if(message.Event!=NetworkEventKind.AudioCue)return false;
            var cue=JsonUtility.FromJson<NetworkSound>(message.Payload);
            return cue.Bus==(int)GameAudioBus.WorldProjectile&&manager.Catalog.Audio(cue.Clip)==expected&&cue.Volume>0&&cue.Volume<=limit+.00001f
                &&cue.Follower.Kind==NetworkTargetKind.Projectile&&manager.Entities.ContainsKey(cue.Follower)&&HasVoice(expected,GameAudioBus.WorldProjectile);
        }
        manager.Events.Subscribe(nail.GetComponent<NetworkEntity>().Target,m=>heardNail|=ValidFlight(m,nailClip,.0375f));
        manager.Events.Subscribe(boss.GetComponent<NetworkEntity>().Target,m=>heardMud|=ValidFlight(m,mudClip,.05f));
        var p2=manager.Entities[new NetworkTarget(NetworkTargetKind.Player,2)];
        if(host)
        {
            const System.Reflection.BindingFlags flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;
            Vector2 muzzle=p2.transform.position+Vector3.down*2;
            typeof(NailGunnerAttack).GetField("aimPoint",flags).SetValue(nail,muzzle+Vector2.right*10);
            typeof(NailGunnerAttack).GetField("attackTarget",flags).SetValue(nail,null);
            typeof(NailGunnerAttack).GetMethod("FireProjectile",flags).Invoke(nail,new object[]{muzzle});
            var shot=FindFirstObjectByType<NailGunnerProjectile>();
            Check(shot&&shot.GetComponent<ProjectileFlightSound>(),"Actual NailGunner release attaches the configured flight cue");
        }
        if(!host)yield return Until(()=>heardNail,"Guest hears quiet nail air movement from host in lobby",5);
        yield return Barrier("nail-flight");
        if(host)foreach(var shot in FindObjectsByType<NailGunnerProjectile>())Destroy(shot.gameObject);
        yield return new WaitForSecondsRealtime(.8f);
        if(host)
        {
            var prefab=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Stage1/SlabMihail/SlabMihailConcreteSludge.prefab");
            var shot=Instantiate(prefab,p2.transform.position+Vector3.down*2,Quaternion.identity);
            shot.GetComponent<SlabMihailConcreteSludge>().Initialize(Vector2.right,12,20,boss.transform);
        }
        if(!host)yield return Until(()=>heardMud,"Guest hears quiet Mihail mud air movement from host in lobby",5);
        yield return Barrier("mud-flight");
        if(host)foreach(var shot in FindObjectsByType<SlabMihailConcreteSludge>())Destroy(shot.gameObject);
        yield return new WaitForSecondsRealtime(.8f);
        Check(GameAudio.ActiveVoiceCount==0,"Enemy flight cues end with their projectiles and remain silent in the host lobby");
        if(host)boss.GetComponent<SlabMihailAudio>().Hurt();
        if(!host)yield return Until(()=>bossCues>0,"Guest receives boss hurt sound from a host viewing lobby",5);
        yield return new WaitForSecondsRealtime(.8f);yield return Barrier("hurt");
        if(host)boss.TakeItemDamage(100000,player.transform.position,false);
        yield return Until(()=>stage.MusicSuppressed,"Boss death permanently latches music silence on both peers",5);
        yield return new WaitForSecondsRealtime(.6f);
        Check(!stage.MusicSource.isPlaying&&!music.BossSource.isPlaying,"Normal and boss loops are stopped despite living regular enemies");
        if(!host)Check(bossCues>=2,"Death voice also reaches the surviving guest");
        yield return new WaitForSecondsRealtime(4);
        Check(stage&&(host||!stage.IsExiting)&&stage.MusicSuppressed&&!stage.MusicSource.isPlaying,"Corpse removal cannot restart music in co-op");
        Check(FindObjectsByType<TrowelManiacHealth>().Any(h=>h.IsAlive),"The regression includes living pursuers");
        yield return Barrier("finished");
    }
}
