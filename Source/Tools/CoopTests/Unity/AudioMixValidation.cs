using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Unity.Collections;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

[InitializeOnLoad]
public static class AudioMixValidation
{
    static AudioMixValidation(){EditorApplication.playModeStateChanged+=s=>{
        if(s==PlayModeStateChange.EnteredPlayMode&&SessionState.GetBool("AudioMixReview",false))
        {SessionState.SetBool("AudioMixReview",false);new GameObject("Audio mix review").AddComponent<AudioMixRunner>();}
    };}
    public static void Run()
    {
        if(!Application.dataPath.Contains("LCNC-MergeVerification-"))throw new Exception("Owned clone only");
        SessionState.SetBool("AudioMixReview",true);EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
        EditorSceneManager.playModeStartScene=null;EditorApplication.EnterPlaymode();
    }
}
public sealed class AudioMixRunner:MonoBehaviour
{
    const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
    readonly List<float> recording=new();bool capture;int channels;string output;bool rendererStarted;
    static void Check(bool success,string detail){if(!success)throw new Exception(detail);Debug.Log("AUDIO_MIX_CHECK: "+detail);}
    IEnumerator Until(Func<bool> done,string name,float seconds=15)
    {float deadline=Time.unscaledTime+seconds;while(!done()&&Time.unscaledTime<deadline)yield return null;Check(done(),name);}
    IEnumerator Start()
    {
        DontDestroyOnLoad(gameObject);var args=Environment.GetCommandLineArgs();int at=Array.IndexOf(args,"-coopTestDirectory");
        output=at<0?Path.Combine(Path.GetDirectoryName(Application.dataPath),"AudioReview"):args[at+1];Directory.CreateDirectory(output);
        channels=AudioSettings.speakerMode==AudioSpeakerMode.Mono?1:2;
        rendererStarted=AudioRenderer.Start();Check(rendererStarted,"Native audio renderer captures the actual mixer output without speaker playback");AudioListener.volume=1;
        var stack=new Stack<IEnumerator>();stack.Push(Test());
        while(stack.Count>0)
        {
            object step;
            try{var test=stack.Peek();if(!test.MoveNext()){stack.Pop();continue;}step=test.Current;if(step is IEnumerator nested){stack.Push(nested);continue;}}
            catch(Exception e){Debug.LogError("AUDIO_MIX_FAIL: "+e);Finish();EditorApplication.Exit(1);yield break;}
            yield return step;
        }
        Finish();Debug.Log("AUDIO_MIX_PASS: music death latch, early kill, fresh stage reset, native bus routing, duck/recovery, bounded voices, flight shutdown, scene cleanup and captured mix headroom");EditorApplication.Exit(0);
    }
    void LateUpdate()
    {
        if(!rendererStarted)return;
        int frames=AudioRenderer.GetSampleCountForCaptureFrame();
        using(var buffer=new NativeArray<float>(Mathf.Max(0,frames*channels),Allocator.Temp))
        {if(AudioRenderer.Render(buffer)&&capture)for(int i=0;i<buffer.Length;i++)recording.Add(buffer[i]);}
    }
    void Finish(){AudioListener.volume=0;if(rendererStarted)AudioRenderer.Stop();rendererStarted=false;}
    void FreezeEnemies()
    {
        foreach(var enemy in FindObjectsByType<EnemyNavigationAgent>())
        {
            if(enemy.TryGetComponent<Stage1EnemyWorkPost>(out var post))post.enabled=false;
            foreach(var b in enemy.GetComponents<MonoBehaviour>())if(b.GetType().Name.EndsWith("Attack")||b.GetType().Name.EndsWith("Movement")){b.StopAllCoroutines();b.enabled=false;}
            enemy.enabled=false;if(enemy.TryGetComponent<Rigidbody2D>(out var body))body.linearVelocity=Vector2.zero;
        }
    }
    IEnumerator Test()
    {
        yield return SceneManager.LoadSceneAsync(GameFlow.FirstStageScenePath);FreezeEnemies();
        var stage=FindAnyObjectByType<StagePresentation>();yield return Until(()=>stage.MusicReady,"Fresh stage entrance starts normal music");
        var settings=GameAudio.Settings;Check(settings&&settings.channels.Length==10,"Ten mix buses configured");
        foreach(var channel in settings.channels)Check(channel.group&&settings.mixer.GetFloat(channel.Parameter,out float level),"Exposed bus "+channel.bus);
        Check(stage.MusicSource.outputAudioMixerGroup==settings.Find(GameAudioBus.Music).group,"Stage music routed through Music bus");
        float baseMusic=settings.Find(GameAudioBus.Music).gainDb;
        yield return Until(()=>settings.mixer.GetFloat("MusicGain",out float gain)&&Mathf.Abs(gain-baseMusic)<.05f,"Music bus settles before the focus test");
        float nominal=stage.MusicSource.volume;settings.mixer.GetFloat("MusicGain",out float before);GameAudio.FocusPlayer(.4f);
        yield return Until(()=>settings.mixer.GetFloat("MusicGain",out float gain)&&Mathf.Abs(gain-before-settings.musicDuckDb)<.05f,"Configured focus attenuation reached",2);
        settings.mixer.GetFloat("MusicGain",out float ducked);
        Check(ducked<before&&Mathf.Abs(ducked-before-settings.musicDuckDb)<.05f&&Mathf.Abs(stage.MusicSource.volume-nominal)<.001f,"Player focus uses the configured mix attenuation, preserving source fade levels");
        yield return new WaitForSecondsRealtime(.9f);settings.mixer.GetFloat("MusicGain",out float recovered);
        Check(Mathf.Abs(recovered-before)<.05f,"Music mix recovers smoothly");
        var fire=AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Player/Audio/Projectiles/FireballFlight.mp3");
        for(int i=0;i<100;i++)GameAudio.Play(fire,GameAudioBus.WorldProjectile,stage.gameObject.scene,Camera.main.transform.position,.1f,.15f);
        Check(GameAudio.ActiveVoiceCount<=3,"A projectile swarm has a bounded shared voice count");
        yield return new WaitForSecondsRealtime(.4f);Check(GameAudio.ActiveVoiceCount==0,"Voice pool releases finished cues");
        var player=FindAnyObjectByType<PlayerAttack>();
        var projectile=Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Player/Scripts/ItemPickup/ItemsFolder/ItemProjectiles/FireBall.prefab"));
        projectile.transform.position=player.transform.position;projectile.GetComponent<ProjectileFlightSound>().Begin(player);Destroy(projectile);
        yield return new WaitForSecondsRealtime(.25f);Check(GameAudio.ActiveVoiceCount==0,"Projectile destruction softly stops its flight cue");
        var boss=FindAnyObjectByType<SlabMihailHealth>();var bossMusic=boss.GetComponent<SlabMihailMusic>();
        bossMusic.enabled=false;bossMusic.BossSource.volume=.66f;bossMusic.BossSource.Play();
        capture=true;recording.Clear();
        var hitClip=new SerializedObject(player).FindProperty("hitSound").objectReferenceValue as AudioClip;
        var grunt=AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Stage1/SlabMihail/Audio/Hurt/MalePainGrunt.mp3");
        for(int burst=0;burst<7;burst++)
        {
            GameAudio.FocusPlayer();
            GameAudio.Play(hitClip,GameAudioBus.Player,player.gameObject.scene,player.transform.position,.36f,.5f,.31f,priority:65);
            for(int i=0;i<10;i++)GameAudio.Play(fire,i<5?GameAudioBus.PlayerProjectile:GameAudioBus.WorldProjectile,player.gameObject.scene,player.transform.position,.14f,.55f,.4f);
            for(int i=0;i<8;i++)GameAudio.Play(grunt,i<4?GameAudioBus.Enemy:GameAudioBus.Boss,player.gameObject.scene,player.transform.position,.16f,.6f);
            yield return new WaitForSecondsRealtime(.45f);
        }
        capture=false;Check(recording.Count>10000,"Captured rendered audio samples");
        float peak=recording.Max(v=>Mathf.Abs(v));double rms=Math.Sqrt(recording.Sum(v=>(double)v*v)/recording.Count);
        Check(peak>.005f&&peak<.98f&&rms>.0001,"Dense mix is audible and retains output headroom");
        File.WriteAllText(Path.Combine(output,"mix-metrics.json"),"{\"peak\":"+peak.ToString(System.Globalization.CultureInfo.InvariantCulture)+",\"rms\":"+rms.ToString(System.Globalization.CultureInfo.InvariantCulture)+",\"samples\":"+recording.Count+",\"sampleRate\":"+AudioSettings.outputSampleRate+"}");
        WriteWav(Path.Combine(output,"dense-combat-mix.wav"));
        Check(FindObjectsByType<TrowelManiacHealth>().Any(h=>h.IsAlive),"Regular enemies remain alive for the boss-death regression");
        var data=new SerializedObject(boss);data.FindProperty("victory").FindPropertyRelative("clearDelay").floatValue=30;data.ApplyModifiedPropertiesWithoutUndo();
        boss.TakeItemDamage(100000,player.transform.position,false);
        yield return new WaitForSecondsRealtime(.55f);
        Check(stage.MusicSuppressed&&!stage.MusicSource.isPlaying&&!bossMusic.BossSource.isPlaying,"Boss death silences both loops while enemies remain");
        yield return new WaitForSecondsRealtime(3);
        Check(stage&&!stage.IsExiting&&stage.MusicSuppressed&&!stage.MusicSource.isPlaying&&stage.MusicSource.volume==0,"Corpse removal cannot restore normal background music");
        yield return SceneManager.LoadSceneAsync(GameFlow.FirstStageScenePath);FreezeEnemies();stage=FindAnyObjectByType<StagePresentation>();
        yield return Until(()=>FindAnyObjectByType<SlabMihailHealth>(),"New map actors initialized");FreezeEnemies();
        yield return Until(()=>stage.MusicReady,"A new stage can play music again");
        yield return SceneManager.LoadSceneAsync(GameFlow.FirstStageScenePath);stage=FindAnyObjectByType<StagePresentation>();
        yield return Until(()=>FindAnyObjectByType<SlabMihailHealth>(),"Early-kill map actors initialized");FreezeEnemies();boss=FindAnyObjectByType<SlabMihailHealth>();
        data=new SerializedObject(boss);data.FindProperty("victory").FindPropertyRelative("clearDelay").floatValue=30;data.ApplyModifiedPropertiesWithoutUndo();
        boss.TakeItemDamage(100000,FindAnyObjectByType<PlayerAttack>().transform.position,false);
        yield return new WaitForSecondsRealtime(2.5f);Check(stage.MusicSuppressed&&!stage.MusicSource.isPlaying,"A death during the entrance cannot later start its music coroutine");
        yield return SceneManager.LoadSceneAsync(GameFlow.MainMenuScenePath);yield return new WaitForSecondsRealtime(.3f);
        Check(GameAudio.ActiveVoiceCount==0,"Scene unload clears persistent pooled stage voices");
        Check(FindObjectsByType<AudioSource>().Where(s=>s.clip).All(s=>s.outputAudioMixerGroup),"Menu and generator sources also use the shared mix");
    }
    void WriteWav(string path)
    {
        using(var writer=new BinaryWriter(File.Create(path)))
        {writer.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));writer.Write(36+recording.Count*2);writer.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt "));writer.Write(16);writer.Write((short)1);writer.Write((short)channels);writer.Write(AudioSettings.outputSampleRate);writer.Write(AudioSettings.outputSampleRate*channels*2);writer.Write((short)(channels*2));writer.Write((short)16);writer.Write(System.Text.Encoding.ASCII.GetBytes("data"));writer.Write(recording.Count*2);foreach(float value in recording)writer.Write((short)Mathf.RoundToInt(Mathf.Clamp(value,-1,1)*32767));}
    }
}
