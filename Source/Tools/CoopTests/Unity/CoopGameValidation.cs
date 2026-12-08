using System;
using System.IO;
using System.Linq;
using System.Collections;
using System.Threading.Tasks;
using HorsingAround.Networking;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

[InitializeOnLoad]
public static class CoopGameValidation
{
    static CoopGameValidation(){EditorApplication.playModeStateChanged+=s=>{if(s==PlayModeStateChange.EnteredPlayMode&&SessionState.GetBool("CoopGameTest",false)){SessionState.SetBool("CoopGameTest",false);new GameObject("Co-op game validation").AddComponent<CoopGameRunner>();}};}
    public static void Host()=>Begin(true);
    public static void Guest()=>Begin(false);
    static void Begin(bool host)
    {
        if(!Application.dataPath.Contains("LCNC-MergeVerification-"))throw new Exception("Owned validation clone only");
        SessionState.SetBool("CoopTestHost",host);SessionState.SetBool("CoopGameTest",true);EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);EditorSceneManager.playModeStartScene=null;EditorApplication.EnterPlaymode();
    }
}
public sealed class CoopGameRunner:MonoBehaviour
{
    readonly System.Collections.Generic.HashSet<ItemPickupSound> pickupVoices = new();
    bool trackingPickupVoices;
    void LateUpdate()
    {
        if(trackingPickupVoices)foreach(var voice in FindObjectsByType<ItemPickupSound>())pickupVoices.Add(voice);
    }
    private int runtimeExceptions;
    string directory;bool host;NetworkManager manager;NetworkEntity victim;
    static void Check(bool success,string detail){if(!success){Debug.LogError("COOP_GAME_FAIL: "+detail);EditorApplication.Exit(1);throw new Exception(detail);}Debug.Log("COOP_GAME_CHECK: "+detail);}
    static void Write(string path,string value){File.WriteAllText(path+".tmp",value);if(File.Exists(path))File.Delete(path);File.Move(path+".tmp",path);}
    IEnumerator Start()
    {
        DontDestroyOnLoad(gameObject);AudioListener.volume=0;host=SessionState.GetBool("CoopTestHost",false);
        var args=Environment.GetCommandLineArgs();directory=args[Array.IndexOf(args,"-coopTestDirectory")+1];Directory.CreateDirectory(directory);
        var work=Test();while(true){object step;try{if(!work.MoveNext())break;step=work.Current;}catch(Exception e){Debug.LogError("COOP_GAME_FAIL: "+e);Write(Path.Combine(directory,(host?"host":"guest")+"-failed.txt"),e.ToString());EditorApplication.Exit(1);yield break;}yield return step;}
        Check(runtimeExceptions==0,"Gameplay finishes without unhandled Unity exceptions");
        Debug.Log("COOP_GAME_PASS: "+(host?"host":"guest")+" identical seeded world, owner-local movement, replicated avatars, remote damage, status ticks and item ownership.");EditorApplication.Exit(0);
    }
    IEnumerator WaitFile(string name,float seconds=120)
    {
        float end=Time.realtimeSinceStartup+seconds;while(!File.Exists(Path.Combine(directory,name))&&Time.realtimeSinceStartup<end)yield return null;Check(File.Exists(Path.Combine(directory,name)),"Received "+name);
    }
    IEnumerator Test()
    {
        Write(Path.Combine(directory,(host?"host":"guest")+"-loaded.txt"),"ready");
        yield return WaitFile((host?"guest":"host")+"-loaded.txt",240);
        var facade=new GameObject("Signalling facade").AddComponent<P2PSession>();
        if(host)
        {
            var offer=CoopIceTestConfiguration.CreateOffer(facade);while(!offer.IsCompleted)yield return null;Write(Path.Combine(directory,"offer.txt"),offer.GetAwaiter().GetResult());
            yield return WaitFile("answer.txt");var answer=facade.AcceptAnswer(File.ReadAllText(Path.Combine(directory,"answer.txt")));while(!answer.IsCompleted)yield return null;answer.GetAwaiter().GetResult();
        }
        else
        {
            yield return WaitFile("offer.txt");var answer=facade.AcceptOffer(File.ReadAllText(Path.Combine(directory,"offer.txt")));while(!answer.IsCompleted)yield return null;Write(Path.Combine(directory,"answer.txt"),answer.GetAwaiter().GetResult());
        }
        float end=Time.realtimeSinceStartup+40;while(!facade.IsConnected&&Time.realtimeSinceStartup<end)yield return null;Check(facade.IsConnected,"Real cross-process WebRTC connection open");
        if(host) yield return CoopIceTestConfiguration.VerifyHostPath();
        manager=NetworkManager.StartCoop(facade);
        end=Time.realtimeSinceStartup+70;while(manager&&!manager.IsRunning&&Time.realtimeSinceStartup<end)yield return null;
        Check(manager&&manager.IsRunning,"Stage barrier reaches Running");Check(manager.LocalPlayer.IsOwner,"Original avatar stays locally owned");
        Application.logMessageReceived+=(message,stack,type)=>{if(type==LogType.Exception)runtimeExceptions++;};
        Check(manager.Entities.Values.Count(e=>e&&e.State.Target.Kind==NetworkTargetKind.Player)==2,"Two players in each world");
        Check(manager.Entities.Values.Where(e=>e&&e.State.Target.Kind==NetworkTargetKind.Enemy).All(e=>e.State.Owner==NetworkPeer.Player1),"All enemies and boss initially on Player1");
        if(!host) foreach(var enemy in manager.Entities.Values.Where(e=>e&&e.Target.Kind==NetworkTargetKind.Enemy))
            foreach(var behaviour in enemy.GetComponents<MonoBehaviour>())
                if(behaviour is TrowelManiacMovement || behaviour is TrowelManiacAttack || behaviour is PourGuyMovement || behaviour is PourGuyAttack
                    || behaviour is NailGunnerMovement || behaviour is NailGunnerAttack || behaviour is SlabMihailMovement || behaviour is SlabMihailAttack
                    || behaviour is EnemyNavigationAgent || behaviour is Stage1EnemyWorkPost || behaviour is EnemyPushResistance)
                    Check(!behaviour.enabled,"Replica AI stays disabled before the test freezes any combat: "+behaviour.GetType().Name);
        Write(Path.Combine(directory,(host?"host":"guest")+"-world.txt"),manager.World.MapHash);
        yield return WaitFile((host?"guest":"host")+"-world.txt");Check(File.ReadAllText(Path.Combine(directory,(host?"guest":"host")+"-world.txt"))==manager.World.MapHash,"Identical complete map hierarchy and item rolls");
        // Freeze combat brains for a repeatable, isolated damage assertion.
        foreach(var e in manager.Entities.Values.Where(e=>e&&e.State.Target.Kind==NetworkTargetKind.Enemy))foreach(var mb in e.GetComponents<MonoBehaviour>())if(mb is TrowelManiacMovement||mb is TrowelManiacAttack||mb is PourGuyMovement||mb is PourGuyAttack||mb is NailGunnerMovement||mb is NailGunnerAttack||mb is SlabMihailMovement||mb is SlabMihailAttack)mb.enabled=false;
        victim=manager.Entities.Values.Where(e=>e&&e.GetComponent<TrowelManiacHealth>()).OrderBy(e=>e.State.Target.Id).First();
        if(!host)
        {
            var resistance=victim.GetComponent<EnemyPushResistance>();
            Check(resistance && !resistance.enabled,"Remote enemy push resistance cannot fight interpolation");
            // Disabled MonoBehaviours can still receive Unity collision callbacks.
            // An empty callback must return before accessing its collision data.
            typeof(EnemyPushResistance).GetMethod("OnCollisionStay2D",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)
                .Invoke(resistance,new object[]{null});
        }
        Write(Path.Combine(directory,(host?"host":"guest")+"-victim.txt"),victim.State.Target.Id+","+victim.GetComponent<TrowelManiacHealth>().CurrentHealth);
        yield return WaitFile((host?"guest":"host")+"-victim.txt");
        // Running confirms world synchronization; the deliberately locked stage
        // intro can still be on screen on the slower peer.
        end=Time.realtimeSinceStartup+15;
        while((GameplayInputGate.IsBlocked||SceneTransition.IsTransitioning)&&Time.realtimeSinceStartup<end)yield return null;
        Check(!GameplayInputGate.IsBlocked&&!SceneTransition.IsTransitioning,"Stage intro releases local controls before movement validation");
        // Keyboard input is applied only in this process, through the real controller.
        InputSystem.settings.backgroundBehavior=InputSettings.BackgroundBehavior.IgnoreFocus;
        InputSystem.settings.editorInputBehaviorInPlayMode=InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
        var keyboard=InputSystem.AddDevice<Keyboard>("CoopTestKeyboard");keyboard.MakeCurrent();Vector3 began=manager.LocalPlayer.transform.position;
        for(int i=0;i<80;i++){InputSystem.QueueStateEvent(keyboard,new KeyboardState(host?Key.D:Key.S));InputSystem.Update();keyboard.MakeCurrent();if(i%20==0)Debug.Log("COOP_INPUT_DIAG: scale="+Time.timeScale+" enabled="+manager.LocalPlayer.GetComponent<PlayerMovement>().enabled+" input="+manager.LocalPlayer.GetComponent<PlayerMovement>().MoveInput+" pos="+manager.LocalPlayer.transform.position+" body="+manager.LocalPlayer.GetComponent<Rigidbody2D>().bodyType+" active="+manager.LocalPlayer.gameObject.activeInHierarchy+" pressed="+(host?keyboard.dKey.isPressed:keyboard.sKey.isPressed));yield return null;}
        InputSystem.QueueStateEvent(keyboard,new KeyboardState());yield return new WaitForSecondsRealtime(.5f);
        Check(Vector2.Distance(began,manager.LocalPlayer.transform.position)>.1f,"Local movement runs through PlayerMovement without network roundtrip");
        var p=manager.LocalPlayer.transform.position;Write(Path.Combine(directory,(host?"host":"guest")+"-position.txt"),p.x.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+","+p.y.ToString("R",System.Globalization.CultureInfo.InvariantCulture));
        yield return WaitFile((host?"guest":"host")+"-position.txt");yield return new WaitForSecondsRealtime(.4f);
        var remote=manager.Entities[new NetworkTarget(NetworkTargetKind.Player,(uint)manager.RemotePeer)];var xy=File.ReadAllText(Path.Combine(directory,(host?"guest":"host")+"-position.txt")).Split(',');var expected=new Vector2(float.Parse(xy[0],System.Globalization.CultureInfo.InvariantCulture),float.Parse(xy[1],System.Globalization.CultureInfo.InvariantCulture));
        Check(Vector2.Distance(remote.transform.position,expected)<.35f,"Remote avatar converges after movement stops");
        int before=victim.GetComponent<TrowelManiacHealth>().CurrentHealth;
        Write(Path.Combine(directory,(host?"host":"guest")+"-combat-ready.txt"),before.ToString());
        yield return WaitFile((host?"guest":"host")+"-combat-ready.txt");
        Check(int.Parse(File.ReadAllText(Path.Combine(directory,(host?"guest":"host")+"-combat-ready.txt")))==before,
            "Both peers record the same health before either sends damage");
        if(!host)
        {
            victim.GetComponent<TrowelManiacHealth>().TakeItemDamage(17,victim.transform.position,false);
            FireDamageEffect.TryApply(victim.GetComponent<TrowelManiacHealth>(),2,.25f,1,null,manager.LocalPlayer.GetComponent<ItemSystem>());
            Write(Path.Combine(directory,"hit-requested.txt"),"17+4x2");
        }
        yield return WaitFile("hit-requested.txt");yield return new WaitForSecondsRealtime(2.5f);
        Check(victim.GetComponent<TrowelManiacHealth>().CurrentHealth==before-25,"Remote hit and four owner-side fire ticks commit exactly once and converge");
        Write(Path.Combine(directory,(host?"host":"guest")+"-combat.txt"),victim.GetComponent<TrowelManiacHealth>().CurrentHealth.ToString());
        yield return WaitFile((host?"guest":"host")+"-combat.txt");
        if(!host)
        {
            var melee=manager.LocalPlayer.GetComponent<PlayerAttack>();
            var flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;
            var overlaps=(System.Collections.Generic.List<Collider2D>)typeof(PlayerAttack).GetField("overlappingColliders",flags).GetValue(melee);
            overlaps.Clear(); overlaps.Add(victim.GetComponent<Collider2D>());
            ((System.Collections.Generic.HashSet<Component>)typeof(PlayerAttack).GetField("damagedEnemies",flags).GetValue(melee)).Clear();
            int hp=victim.GetComponent<TrowelManiacHealth>().CurrentHealth;
            bool contact=(bool)typeof(PlayerAttack).GetMethod("DamageOverlaps",flags).Invoke(melee,new object[]{(Vector2)victim.GetComponent<Collider2D>().bounds.center});
            Check(contact,"P2 melee reports immediate contact for its impact sound without waiting for HP confirmation");
            Check(victim.GetComponent<TrowelManiacHealth>().CurrentHealth==hp,"P2 contact does not predict authoritative health or award damage credit");
            Write(Path.Combine(directory,"melee-contact.txt"),melee.AttackDamage.ToString());
        }
        yield return WaitFile("melee-contact.txt");yield return new WaitForSecondsRealtime(.8f);
        Check(victim.GetComponent<TrowelManiacHealth>().CurrentHealth==before-25-int.Parse(File.ReadAllText(Path.Combine(directory,"melee-contact.txt"))),
            "Actual P2 melee overlap commits on the owner exactly once");
        // A reliable attack event has an explicit entity target; no remote
        // controller or hitbox is run a second time.
        int remoteAttacks=0,remoteSounds=0;
        using(manager.Events.Subscribe(remote.Target,m=>{if(m.Event==NetworkEventKind.PlayerAttack)remoteAttacks++;if(m.Event==NetworkEventKind.AudioCue)remoteSounds++;}))
        {
            Write(Path.Combine(directory,(host?"host":"guest")+"-attack-ready.txt"),"ready");yield return WaitFile((host?"guest":"host")+"-attack-ready.txt");
            Check(manager.LocalPlayer.GetComponent<PlayerAttack>().TryAttack(Vector2.right),"Local attack starts immediately");
            yield return new WaitForSecondsRealtime(1.5f);
            Check(remoteAttacks==1,"Remote attack delivered once to the correct entity target");
            Check(remoteSounds>=1,"Player action audio reaches the other peer through its actor target");
        }
        // Configure one real spawned pickup to a deterministic stat boost;
        // both peers request it while standing in valid pickup range.
        var pickupEntity=manager.Entities.Values.Where(e=>e&&e.Target.Kind==NetworkTargetKind.Item).OrderBy(e=>e.NetworkId).First();
        var pickup=pickupEntity.GetComponent<ItemPickup>();var config=new SerializedObject(pickup);
        config.FindProperty("effects").intValue=(int)ItemEffectType.StatBoost;config.FindProperty("damageBonus").intValue=7;
        config.FindProperty("movementSpeedBonus").floatValue=0;config.FindProperty("maxHealthBonus").floatValue=0;
        config.FindProperty("healingBonus").floatValue=0;config.FindProperty("lifeStealPercent").floatValue=0;config.ApplyModifiedPropertiesWithoutUndo();
        foreach(var c in pickupEntity.GetComponentsInChildren<Collider2D>())c.enabled=false;
        Vector2 near=(Vector2)pickup.transform.position+Vector2.down*2.5f;
        manager.LocalPlayer.transform.position=near;manager.LocalPlayer.GetComponent<Rigidbody2D>().position=near;
        yield return new WaitForSecondsRealtime(.6f);
        int totalBefore=manager.Entities.Values.Where(e=>e&&e.Target.Kind==NetworkTargetKind.Player).Sum(e=>e.GetComponent<PlayerAttack>().AttackDamage);
        uint pickupId=pickupEntity.NetworkId;
        int ownBefore=manager.LocalPlayer.GetComponent<PlayerAttack>().AttackDamage;
        pickupVoices.Clear();trackingPickupVoices=true;
        Write(Path.Combine(directory,(host?"host":"guest")+"-pickup-ready.txt"),"ready");yield return WaitFile((host?"guest":"host")+"-pickup-ready.txt");
        pickup.TryCollect(manager.LocalPlayer.GetComponent<ItemSystem>());
        yield return new WaitForSecondsRealtime(1);
        Check(!manager.Entities.ContainsKey(new NetworkTarget(NetworkTargetKind.Item,pickupId)),"Contested pickup removed on both peers");
        int totalAfter=manager.Entities.Values.Where(e=>e&&e.Target.Kind==NetworkTargetKind.Player).Sum(e=>e.GetComponent<PlayerAttack>().AttackDamage);
        Check(totalAfter==totalBefore+7,"Contested item granted exactly once across both players");
        trackingPickupVoices=false;
        Check(pickupVoices.Count==(manager.LocalPlayer.GetComponent<PlayerAttack>().AttackDamage>ownBefore?1:0),"Pickup audio plays once on the collecting peer only");
        var stats=string.Join(",",manager.Entities.Values.Where(e=>e&&e.Target.Kind==NetworkTargetKind.Player).OrderBy(e=>e.NetworkId).Select(e=>e.GetComponent<PlayerAttack>().AttackDamage));
        Write(Path.Combine(directory,(host?"host":"guest")+"-items.txt"),stats);yield return WaitFile((host?"guest":"host")+"-items.txt");
        Check(File.ReadAllText(Path.Combine(directory,(host?"guest":"host")+"-items.txt"))==stats,"Both inventories agree on the pickup winner");
        // Exercise the real persistent puddle and its host -> owning player
        // slowdown, including cleanup when its source is despawned.
        PourGuyPuddle puddle=null;uint puddleId=0;
        if(host)
        {
            puddle=new GameObject("Test mortar puddle").AddComponent<PourGuyPuddle>();puddle.transform.position=near+Vector2.right*100;
            puddle.Initialize(manager.Catalog.Sprites.First(s=>s),null,null,30,1,.4f,.3f,1,10,Vector2.one,Vector2.zero);
            puddleId=puddle.GetComponent<NetworkEntity>().NetworkId;
            remote.GetComponent<MovementSlowdown>().ApplySlowdown(puddle,.4f);
            Write(Path.Combine(directory,"puddle.txt"),puddleId.ToString());
        }
        yield return WaitFile("puddle.txt");puddleId=uint.Parse(File.ReadAllText(Path.Combine(directory,"puddle.txt")));
        yield return new WaitForSecondsRealtime(.5f);
        Check(manager.Entities.ContainsKey(new NetworkTarget(NetworkTargetKind.Projectile,puddleId)),"Persistent ground effect replicated");
        if(!host)Check(Mathf.Abs(manager.LocalPlayer.GetComponent<MovementSlowdown>().SpeedMultiplier-.4f)<.001f,"Remote puddle slows the locally controlled player");
        Write(Path.Combine(directory,(host?"host":"guest")+"-slow.txt"),"checked");yield return WaitFile((host?"guest":"host")+"-slow.txt");
        if(host)Destroy(puddle.gameObject);
        yield return new WaitForSecondsRealtime(.5f);
        Check(!manager.Entities.ContainsKey(new NetworkTarget(NetworkTargetKind.Projectile,puddleId)),"Effect despawn converges");
        Check(Mathf.Abs(manager.LocalPlayer.GetComponent<MovementSlowdown>().SpeedMultiplier-1)<.001f,"Despawn clears slowdown without a stuck debuff");
        uint victimId=victim.NetworkId;
        Write(Path.Combine(directory,(host?"host":"guest")+"-death-ready.txt"),"ready");
        yield return WaitFile((host?"guest":"host")+"-death-ready.txt");
        double deathStarted=Time.realtimeSinceStartupAsDouble; int deathMessages=0;
        var deathTrace=manager.Events.Subscribe(victim.Target,m=>{
            if(m.Event==NetworkEventKind.Despawn||m.Event==NetworkEventKind.EnemyHitRequest) {
                deathMessages++; Debug.Log("COOP_DEATH_EVENT: peer="+(host?"host":"guest")+" kind="+m.Event+" elapsed="+(Time.realtimeSinceStartupAsDouble-deathStarted));
            }
        });
        Debug.Log("COOP_DEATH_BEGIN: peer="+(host?"host":"guest")+" hp="+victim.GetComponent<TrowelManiacHealth>().CurrentHealth+" alive="+victim.State.Alive);
        if(!host)victim.GetComponent<TrowelManiacHealth>().TakeItemDamage(victim.GetComponent<TrowelManiacHealth>().CurrentHealth,victim.transform.position,false);
        end=Time.realtimeSinceStartup+8;
        while(manager.Entities.ContainsKey(new NetworkTarget(NetworkTargetKind.Enemy,victimId))&&Time.realtimeSinceStartup<end)yield return null;
        bool corpseRemains=manager.Entities.TryGetValue(new NetworkTarget(NetworkTargetKind.Enemy,victimId),out var remainingCorpse);
        if(corpseRemains)Debug.Log("COOP_DEATH_DIAG: elapsed="+(Time.realtimeSinceStartupAsDouble-deathStarted)+" hp="+(remainingCorpse?remainingCorpse.GetComponent<TrowelManiacHealth>().CurrentHealth:-1)+" canonical="+manager.Replicas.Entities.ContainsKey(new NetworkTarget(NetworkTargetKind.Enemy,victimId))+" events="+deathMessages);
        deathTrace.Dispose();
        Check(!corpseRemains,"Lethal remote hit finishes the owner's death animation and despawns both corpses");
        var playerTwo=manager.Entities[new NetworkTarget(NetworkTargetKind.Player,2)];
        var playerTwoHealth=playerTwo.GetComponent<PlayerHealthFunctionality>();
        float hpBefore=playerTwo.GetComponent<PlayerHealthFunctionality>().CurrentHealth;
        Write(Path.Combine(directory,(host?"host":"guest")+"-health-ready.txt"),"ready");yield return WaitFile((host?"guest":"host")+"-health-ready.txt");
        if(host)playerTwo.GetComponent<PlayerHealthFunctionality>().TakeDamage(9,true);
        yield return new WaitForSecondsRealtime(.6f);
        Check(playerTwo.GetComponent<PlayerHealthFunctionality>().CurrentHealth==hpBefore-9,"Host NPC damage commits on Player2's owner and converges");
        Write(Path.Combine(directory,(host?"host":"guest")+"-hurt.txt"),"checked");yield return WaitFile((host?"guest":"host")+"-hurt.txt");
        if(host)playerTwo.GetComponent<PlayerHealthFunctionality>().TakeDamage(1000,true);
        yield return new WaitForSecondsRealtime(.7f);
        Check(playerTwo&&playerTwo.GetComponent<PlayerHealthFunctionality>().CurrentHealth==0,"A dead player remains as a replicated avatar");
        Check(manager.IsRunning&&!manager.ApplyingOutcome&&!PlayerDeathSequence.IsPlaying,"One player's death lets the surviving co-op player continue");
        Write(Path.Combine(directory,(host?"host":"guest")+"-done.txt"),"pass");yield return WaitFile((host?"guest":"host")+"-done.txt");
        if(host){manager.StopSession();yield return new WaitForSecondsRealtime(2);}
        else
        {
            end=Time.realtimeSinceStartup+15;while(NetworkManager.Instance&&Time.realtimeSinceStartup<end)yield return null;
            Check(!NetworkManager.Instance,"Peer departure tears down the gameplay session");
            yield return new WaitForSecondsRealtime(1.2f);
            Check(UnityEngine.SceneManagement.SceneManager.GetActiveScene().path==GameFlow.FirstStageScenePath&&Time.timeScale==1,"Disconnect keeps the current solo stage unpaused");
            Check(playerTwoHealth&&playerTwoHealth.CurrentHealth>0,"Downed solo survivor recovers instead of remaining stuck");
            yield return UnityEngine.SceneManagement.SceneManager.LoadSceneAsync(GameFlow.MainMenuScenePath);
        }
    }
}
