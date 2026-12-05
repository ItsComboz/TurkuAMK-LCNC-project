using System;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Audio;

public static class AudioMixPreparation
{
    const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    static Type Type(string name) => AppDomain.CurrentDomain.GetAssemblies().Select(a=>a.GetType("UnityEditor.Audio."+name)).First(t=>t!=null);
    static object Call(object owner,string name,params object[] args) => owner.GetType().GetMethod(name,Flags).Invoke(owner,args);
    static object Get(object owner,string name) => owner.GetType().GetProperty(name,Flags).GetValue(owner);
    public static void Prepare()
    {
        if(!Application.dataPath.Contains("LCNC-MergeVerification-"))throw new Exception("Owned clone only");
        const string mixerPath="Assets/MainGameScripts/Resources/HorsingAroundAudio.mixer";
        var type=Type("AudioMixerController");
        var mixer=AssetDatabase.LoadAssetAtPath<AudioMixer>(mixerPath);
        if(!mixer)mixer=(AudioMixer)type.GetMethod("CreateMixerControllerAtPath",Flags).Invoke(null,new object[]{mixerPath});
        var master=Get(mixer,"masterGroup");var snapshot=Get(mixer,"startSnapshot");
        SetupGroup(mixer,master,snapshot,"Master",-2.5f);
        var channels=new System.Collections.Generic.List<GameAudioSettings.Channel>();
        foreach(GameAudioBus bus in Enum.GetValues(typeof(GameAudioBus)))
        {
            string name=bus.ToString();var group=mixer.FindMatchingGroups("").FirstOrDefault(g=>g.name==name);
            if(!group){group=(AudioMixerGroup)Call(mixer,"CreateNewGroup",name,false);Call(mixer,"AddChildToParent",group,master);}
            float gain=bus switch { GameAudioBus.Music=>-8,GameAudioBus.Ambience=>-9,GameAudioBus.Enemy=>-4,
                GameAudioBus.Partner=>-5,GameAudioBus.Boss=>-1,GameAudioBus.PlayerProjectile=>-3,
                GameAudioBus.WorldProjectile=>-7,GameAudioBus.UI=>-3,GameAudioBus.Outcome=>-1,_=>0 };
            SetupGroup(mixer,group,snapshot,name,gain);
            channels.Add(new GameAudioSettings.Channel{bus=bus,group=group,gainDb=gain,simultaneousVoices=bus switch{
                GameAudioBus.Enemy=>4,GameAudioBus.PlayerProjectile=>3,GameAudioBus.WorldProjectile=>3,
                GameAudioBus.Boss=>4,GameAudioBus.Partner=>3,_=>4}});
        }
        var effects=(Array)Get(master,"effects");
        var compressor=effects.Cast<UnityEngine.Object>().FirstOrDefault(e=>(string)Get(e,"effectName")=="Compressor");
        if(!compressor)
        {
            compressor=(UnityEngine.Object)Activator.CreateInstance(Type("AudioMixerEffectController"),new object[]{"Compressor"});
            Call(compressor,"PreallocateGUIDs");AssetDatabase.AddObjectToAsset(compressor,mixer);Call(master,"InsertEffect",compressor,effects.Length);
        }
        var definitions=Type("MixerEffectDefinitions");
        var parameters=(Array)definitions.GetMethod("GetEffectParameters",Flags).Invoke(null,new object[]{"Compressor"});
        foreach(var parameter in parameters)
        {
            string name=(string)parameter.GetType().GetField("name",Flags).GetValue(parameter),key=name.ToLowerInvariant();
            float? value=key.Contains("threshold")?-6:key.Contains("ratio")?3:key.Contains("attack")?3:key.Contains("release")?120:key.Contains("make")?0:null;
            if(value.HasValue)Call(compressor,"SetValueForParameter",mixer,snapshot,name,value.Value);
            Debug.Log("AUDIO_COMPRESSOR_PARAMETER: "+name+"="+(value?.ToString()??"default"));
        }
        const string settingsPath="Assets/MainGameScripts/Resources/GameAudioSettings.asset";
        var settings=AssetDatabase.LoadAssetAtPath<GameAudioSettings>(settingsPath);
        if(!settings){settings=ScriptableObject.CreateInstance<GameAudioSettings>();AssetDatabase.CreateAsset(settings,settingsPath);}
        settings.mixer=mixer;settings.channels=channels.ToArray();EditorUtility.SetDirty(settings);EditorUtility.SetDirty(mixer);EditorUtility.SetDirty((UnityEngine.Object)snapshot);
        EditPrefab("Assets/Stage1/SlabMihail/SlabMihail.prefab",root=>{
            var sound=root.GetComponent<SlabMihailAudio>();if(!sound)sound=root.AddComponent<SlabMihailAudio>();
            var data=new SerializedObject(sound);
            Ref(data,"swing",Clip("Assets/Player/Audio/SwingSound/SimpleWhoosh.mp3"));
            Ref(data,"impact",Clip("Assets/Stage1/SlabMihail/Audio/Attack/HammerGroundImpact.mp3"));
            Ref(data,"ultimateImpact",Clip("Assets/Stage1/SlabMihail/Audio/Ultimates/UltimateGroundImpact.mp3"));
            Ref(data,"death",Clip("Assets/Stage1/SlabMihail/Audio/Death/DeathCry.mp3"));
            var clips=AssetDatabase.FindAssets("t:AudioClip",new[]{"Assets/Stage1/SlabMihail/Audio/Hurt"}).Select(id=>Clip(AssetDatabase.GUIDToAssetPath(id))).ToArray();
            var hurt=data.FindProperty("hurt");hurt.arraySize=clips.Length;for(int i=0;i<clips.Length;i++)hurt.GetArrayElementAtIndex(i).objectReferenceValue=clips[i];data.ApplyModifiedPropertiesWithoutUndo();
        });
        const string projectiles="Assets/Player/Scripts/ItemPickup/ItemsFolder/ItemProjectiles/";
        Flight(projectiles+"FireBall.prefab","FireballFlight",.035f,.4f,.65f);
        Flight(projectiles+"NailProjectile.prefab","NailFlight",.0375f,.12f,.55f);
        Flight(projectiles+"MudProjectile.prefab","MudFlight",.05f,.08f,.42f);
        var boss=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Stage1/SlabMihail/SlabMihail.prefab");
        Flight(AssetDatabase.GetAssetPath(new SerializedObject(boss.GetComponent<SlabMihailAttack>()).FindProperty("sludgePrefab").objectReferenceValue),"MudFlight",.05f,.08f,.42f);
        EditPrefab("Assets/Stage1/NailGunner/NailGunner.prefab",root=>{
            var attack=new SerializedObject(root.GetComponent<NailGunnerAttack>());
            Ref(attack,"flightSound",Clip("Assets/Player/Audio/Projectiles/NailFlight.mp3"));
            attack.FindProperty("flightSoundVolume").floatValue=.0375f;
            attack.FindProperty("flightSoundStartTime").floatValue=.12f;
            attack.FindProperty("flightSoundDuration").floatValue=.55f;
            attack.ApplyModifiedPropertiesWithoutUndo();
        });
        EditPrefab("Assets/Player/Prefabs/Player.prefab",root=>{
            var attack=new SerializedObject(root.GetComponent<PlayerAttack>());attack.FindProperty("swingSoundVolume").floatValue=.18f;
            attack.FindProperty("hitSoundVolume").floatValue=.36f;attack.ApplyModifiedPropertiesWithoutUndo();
        });
        AssetDatabase.SaveAssets();AssetDatabase.Refresh();
        HorsingAround.Networking.Editor.NetworkCatalogBuilder.Rebuild();
        Debug.Log("AUDIO_MIX_PREPARED: native mixer, 10 buses, headroom/compressor, Mihail voices and 4 flight prefabs");
    }
    static void SetupGroup(AudioMixer mixer,object group,object snapshot,string name,float gain)
    {
        Call(group,"SetValueForVolume",mixer,snapshot,gain);
        object guid=Call(group,"GetGUIDForVolume");var exposed=(Array)Get(mixer,"exposedParameters");int index=-1;
        for(int i=0;i<exposed.Length;i++)if(exposed.GetValue(i).GetType().GetField("guid",Flags).GetValue(exposed.GetValue(i)).Equals(guid)){index=i;break;}
        if(index<0)
        {
            var path=Activator.CreateInstance(Type("AudioGroupParameterPath"),new[]{group,guid});Call(mixer,"AddExposedParameter",path);
            // Native storage is GUID-ordered, not append-ordered.
            exposed=(Array)Get(mixer,"exposedParameters");index=-1;
            for(int i=0;i<exposed.Length;i++)if(exposed.GetValue(i).GetType().GetField("guid",Flags).GetValue(exposed.GetValue(i)).Equals(guid)){index=i;break;}
            if(index<0)throw new Exception("New exposed parameter missing");
        }
        var entry=exposed.GetValue(index);entry.GetType().GetField("name",Flags).SetValue(entry,name+"Gain");exposed.SetValue(entry,index);
        mixer.GetType().GetProperty("exposedParameters",Flags).SetValue(mixer,exposed);
    }
    static AudioClip Clip(string path){var clip=AssetDatabase.LoadAssetAtPath<AudioClip>(path);if(!clip)throw new Exception("Missing audio "+path);return clip;}
    static void Ref(SerializedObject data,string field,UnityEngine.Object value)=>data.FindProperty(field).objectReferenceValue=value;
    static void EditPrefab(string path,Action<GameObject> edit)
    {var root=PrefabUtility.LoadPrefabContents(path);try{edit(root);PrefabUtility.SaveAsPrefabAsset(root,path);}finally{PrefabUtility.UnloadPrefabContents(root);}}
    static void Flight(string path,string clip,float volume,float start,float duration)
    {
        EditPrefab(path,root=>{var sound=root.GetComponent<ProjectileFlightSound>();if(!sound)sound=root.AddComponent<ProjectileFlightSound>();
            var data=new SerializedObject(sound);Ref(data,"flight",Clip("Assets/Player/Audio/Projectiles/"+clip+".mp3"));
            data.FindProperty("volume").floatValue=volume;data.FindProperty("startTime").floatValue=start;data.FindProperty("duration").floatValue=duration;data.ApplyModifiedPropertiesWithoutUndo();});
    }
}
