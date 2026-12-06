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
public static class CoopSoloValidation
{
    static CoopSoloValidation() { EditorApplication.playModeStateChanged += s => {
        if(s == PlayModeStateChange.EnteredPlayMode && SessionState.GetBool("SoloReview", false))
        { SessionState.SetBool("SoloReview", false); new GameObject("Solo continuation review").AddComponent<CoopSoloRunner>(); }
    }; }
    public static void Host() => Begin(true);
    public static void Guest() => Begin(false);
    static void Begin(bool host)
    {
        if(!Application.dataPath.Contains("LCNC-MergeVerification-")) throw new Exception("Owned clone only");
        SessionState.SetBool("SoloReview", true); SessionState.SetBool("SoloHost", host);
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single); EditorSceneManager.playModeStartScene = null; EditorApplication.EnterPlaymode();
    }
}
public sealed class CoopSoloRunner : MonoBehaviour
{
    string folder; bool host, leaving;
    string Own => host ? "host" : "guest";
    void Check(bool success, string detail) { if(!success) throw new Exception(detail); Debug.Log("COOP_SOLO_CHECK: " + detail); }
    void Write(string name) => File.WriteAllText(Path.Combine(folder, name + ".txt"), "ready");
    IEnumerator Until(Func<bool> done, string detail, float seconds = 90)
    { double end=Time.realtimeSinceStartupAsDouble+seconds; while(!done()&&Time.realtimeSinceStartupAsDouble<end)yield return null; Check(done(),detail); }
    IEnumerator Barrier(string label)
    { Write(Own+label); yield return Until(()=>File.Exists(Path.Combine(folder,(host?"guest":"host")+label+".txt")),label); }
    IEnumerator Start()
    {
        DontDestroyOnLoad(gameObject); AudioListener.volume=0;
        var args=Environment.GetCommandLineArgs(); folder=args[Array.IndexOf(args,"-coopTestDirectory")+1];
        host=SessionState.GetBool("SoloHost",false); leaving=host==args.Contains("-hostLeaves");
        var stack=new Stack<IEnumerator>(); stack.Push(Test());
        while(stack.Count>0)
        {
            object step;
            try { var test=stack.Peek(); if(!test.MoveNext()){stack.Pop();continue;} step=test.Current; if(step is IEnumerator nested){stack.Push(nested);continue;} }
            catch(Exception e){Debug.LogError("COOP_SOLO_FAIL: "+e);EditorApplication.Exit(1);yield break;}
            yield return step;
        }
        Debug.Log("COOP_SOLO_PASS: "+Own+" "+(leaving?"left cleanly":"continued current stage with live AI, physics, HP and boss victory")); EditorApplication.Exit(0);
    }
    IEnumerator Test()
    {
        yield return SceneManager.LoadSceneAsync(GameFlow.MainMenuScenePath);
        var peer=FindFirstObjectByType<P2PSession>();
        if(host)
        {
            var offer=peer.CreateOffer(); while(!offer.IsCompleted)yield return null; File.WriteAllText(Path.Combine(folder,"offer.txt"),offer.GetAwaiter().GetResult());
            yield return Until(()=>File.Exists(Path.Combine(folder,"answer.txt")),"answer");
            var accepted=peer.AcceptAnswer(File.ReadAllText(Path.Combine(folder,"answer.txt")));while(!accepted.IsCompleted)yield return null;accepted.GetAwaiter().GetResult();
        }
        else
        {
            yield return Until(()=>File.Exists(Path.Combine(folder,"offer.txt")),"offer");
            var answer=peer.AcceptOffer(File.ReadAllText(Path.Combine(folder,"offer.txt")));while(!answer.IsCompleted)yield return null;File.WriteAllText(Path.Combine(folder,"answer.txt"),answer.GetAwaiter().GetResult());
        }
        yield return Until(()=>NetworkManager.Instance&&NetworkManager.Instance.Lobby.CanReady,"connected lobby");
        var manager=NetworkManager.Instance; manager.Lobby.ReadyUp();
        yield return Until(()=>manager.IsRunning&&manager.LocalPlayer,"running");
        var player=manager.LocalPlayer.GetComponent<PlayerHealthFunctionality>(); player.ApplyNetworkHealth(7300,10000);
        var boss=FindFirstObjectByType<SlabMihailHealth>();
        if(host)boss.ApplyNetworkHealth(1177,boss.NetworkMaxHealth);
        yield return new WaitForSecondsRealtime(2.5f);
        if(leaving) { manager.Lobby.ReturnToLobby(); yield return Until(()=>manager.Lobby.LocalInLobby&&SceneManager.GetSceneByPath(GameFlow.MainMenuScenePath).isLoaded&&!SceneTransition.IsTransitioning,"leaver in lobby"); }
        yield return Barrier("before-leave");
        if(leaving)
        {
            manager.Lobby.Leave(); yield return Until(()=>!NetworkManager.Instance,"leaver disconnected");
            yield return Until(()=>SceneManager.GetActiveScene().path==GameFlow.MainMenuScenePath&&!SceneManager.GetSceneByPath(GameFlow.FirstStageScenePath).isLoaded,"leaver menu only");
            yield return Barrier("solo-checked"); yield break;
        }
        Vector3 position=player.transform.position; float hp=player.CurrentHealth;
        yield return Until(()=>!NetworkManager.Instance,"peer detaches"); yield return new WaitForSecondsRealtime(.6f);
        Check(SceneManager.GetActiveScene().path==GameFlow.FirstStageScenePath,"same stage stays active");
        Check(player&&player.CurrentHealth==hp&&player.MaxHealth==10000,"local health preserved");
        Check(Vector3.Distance(player.transform.position,position)<.5f,"no respawn");
        Check(FindObjectsByType<NetworkEntity>().Length==0,"no retired ownership guards");
        Check(FindObjectsByType<PlayerHealthFunctionality>().Length==1,"departed player removed");
        Check(FindObjectsByType<PlayerPeerIndicator>().Length==0,"overhead marker faded out");
        Check(boss&&boss.CurrentHealth>=1177&&boss.CurrentHealth<1200,"boss HP preserved");
        Check(boss.GetComponent<SlabMihailMovement>().enabled&&boss.GetComponent<SlabMihailAttack>().enabled,"boss simulation active");
        foreach(var nav in FindObjectsByType<EnemyNavigationAgent>())
            if(nav.GetComponent<IItemDamageable>()?.IsAlive==true)
            {
                Check(nav.enabled,"live enemy navigation enabled"); Check(nav.GetComponent<Rigidbody2D>().bodyType==(nav.GetComponent<SlabMihailHealth>()?RigidbodyType2D.Kinematic:RigidbodyType2D.Dynamic),"live enemy physics restored");
                foreach(var image in nav.GetComponentsInChildren<SpriteRenderer>())
                    if(image.sharedMaterial&&image.sharedMaterial.HasProperty("_DeathFade"))
                    {
                        var block=new MaterialPropertyBlock();image.GetPropertyBlock(block);
                        Check(!block.HasFloat("_DeathFade")||block.GetFloat("_DeathFade")>.99f,"live enemy artwork stays opaque after solo continuation");
                    }
            }
        var victim=FindObjectsByType<TrowelManiacHealth>().First(); int before=victim.CurrentHealth; victim.TakeDamage(5);
        Check(victim.CurrentHealth<before,"solo damage applies locally");
        // Replica-dead bosses must still permit victory after a host departure.
        Stage1VictoryCondition.NotifyBossDefeated(boss,boss.VictorySettings); // alive boss deliberately ignored
        Check(!FindObjectsByType<Stage1VictoryCondition>().Any(c=>c.BossDefeated),"live boss cannot trigger victory");
        boss.TakeItemDamage(100000,player.transform.position,false);
        Check(FindObjectsByType<Stage1VictoryCondition>().Any(c=>c.BossDefeated),"solo boss death activates the normal victory condition");
        yield return Barrier("solo-checked");
    }
}
