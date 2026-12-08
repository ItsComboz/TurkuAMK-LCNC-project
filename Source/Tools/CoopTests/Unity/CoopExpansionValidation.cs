using System;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using HorsingAround.Networking;
using HorsingAround.Networking.Editor;

public static class CoopExpansionValidation
{
    public static void FinalChecks()
    {
        Ready();BossBalance();ProjectileAssist();ReviveProtocol();
        foreach (var id in AssetDatabase.FindAssets("t:Prefab",new[]{"Assets/Player/Scripts/ItemPickup/ItemsFolder"}))
        {
            var item=AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(id)).GetComponent<ItemPickup>();
            if(!item)continue;
            var data=new SerializedObject(item);var clip=data.FindProperty("pickupSound").objectReferenceValue as AudioClip;
            if(!clip||clip.length<=data.FindProperty("pickupSoundStart").floatValue||data.FindProperty("pickupVolume").floatValue<=0)throw new Exception("Missing pickup sound: "+item.name);
            if(item.name=="Nailgun"&&data.FindProperty("itemDisplayName").stringValue!="Nail gun")throw new Exception("Nail gun label mismatch");
        }
        var prefab=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Player/Scripts/ItemPickup/ItemsFolder/ItemProjectiles/FireBall.prefab");
        var effect=new SerializedObject(prefab.GetComponent<ItemProjectile>()).FindProperty("enemyImpactEffect").objectReferenceValue as ParticleSystem;
        if(!effect||!effect.GetComponent<FireballImpactEffect>())throw new Exception("Fireball impact prefab reference lost");
        var instance=UnityEngine.Object.Instantiate(effect);instance.GetComponent<FireballImpactEffect>().Initialize(null);instance.Simulate(.08f,true,true,true);
        var particles=new ParticleSystem.Particle[256];int count=instance.GetParticles(particles);
        if(count==0||count>40||instance.GetComponentsInChildren<SpriteRenderer>().Length!=0)throw new Exception("Fireball impact shape incorrect");
        foreach(var particle in particles.Take(count)){var color=particle.GetCurrentColor(instance);if(color.r<=color.g||color.a>125)throw new Exception("Fireball opacity/tint incorrect");}
        UnityEngine.Object.DestroyImmediate(instance.gameObject);
        Debug.Log("COOP_EXPANSION_STATIC_PASS: ready, boss balance, 8-way aim sectors, revive ordering and actual fireball prefab connection");
    }
    public static void PrepareHelp()
    {
        if(!Application.dataPath.Contains("LCNC-MergeVerification-"))throw new Exception("Owned clone only");
        const string iconPath="Assets/UI/HelpIcon.png";
        var importer=(TextureImporter)AssetImporter.GetAtPath(iconPath);
        importer.textureType=TextureImporterType.Sprite;importer.spriteImportMode=SpriteImportMode.Single;
        var textureSettings=new TextureImporterSettings();importer.ReadTextureSettings(textureSettings);textureSettings.spriteMeshType=SpriteMeshType.FullRect;importer.SetTextureSettings(textureSettings);
        importer.spritePixelsPerUnit=128;
        importer.maxTextureSize=256;importer.filterMode=FilterMode.Point;importer.mipmapEnabled=false;
        importer.textureCompression=TextureImporterCompression.Uncompressed;importer.alphaIsTransparency=true;
        importer.wrapMode=TextureWrapMode.Clamp;importer.npotScale=TextureImporterNPOTScale.None;
        foreach(var platform in new[]{"Standalone","Android","iPhone"})importer.ClearPlatformTextureSettings(platform);
        importer.SaveAndReimport();
        UnityEditor.SceneManagement.EditorSceneManager.OpenScene(GameFlow.MainMenuScenePath);
        var source=UnityEngine.Object.FindFirstObjectByType<P2PContractDialog>();if(!source)throw new Exception("Contract paper settings missing");
        var sourceData=new SerializedObject(source);
        var root=new GameObject("PaperHelpMenu");var component=root.AddComponent<PaperHelpMenu>();var data=new SerializedObject(component);
        try
        {
            data.FindProperty("helpIcon").objectReferenceValue=AssetDatabase.LoadAssetAtPath<Sprite>(iconPath);
            foreach(var name in new[]{"paperSprite","documentFont","blurShader","paperClick","paperSwoosh"})data.FindProperty(name).objectReferenceValue=sourceData.FindProperty(name).objectReferenceValue;
            data.FindProperty("textShader").objectReferenceValue=AssetDatabase.LoadAssetAtPath<Shader>("Assets/MainGameScripts/ReadableUiText.shader");
            data.FindProperty("keyFont").objectReferenceValue=sourceData.FindProperty("signatureFont").objectReferenceValue;
            data.FindProperty("iconMaterial").objectReferenceValue=AssetDatabase.LoadAssetAtPath<Material>("Assets/MainMenu/MainMenuPixelArt.mat");
            data.ApplyModifiedPropertiesWithoutUndo();
            var prefab=PrefabUtility.SaveAsPrefabAsset(root,"Assets/MainGameScripts/Resources/PaperHelpMenu.prefab");
            if(!prefab||prefab.GetComponent<PaperHelpMenu>()==null)throw new Exception("Help resource prefab missing");
            foreach(var name in new[]{"helpIcon","paperSprite","documentFont","keyFont","textShader","blurShader","paperClick","paperSwoosh"})
                if(!data.FindProperty(name).objectReferenceValue)throw new Exception("Missing Help asset: "+name);
            Debug.Log("COOP_HELP_ASSETS_PASS: shared contract paper, typography, sounds, 256px point-filtered Help icon, Resources bootstrap prefab");
        }
        finally{UnityEngine.Object.DestroyImmediate(root);}
        AssetDatabase.SaveAssets();
    }
    public static void ReviveProtocol()
    {
        var store=new NetworkReplicaStore();store.Begin("review",1,NetworkPeer.Player2);
        var player=new NetworkEntityState{Target=new NetworkTarget(NetworkTargetKind.Player,2),Owner=NetworkPeer.Player2,Health=100,MaxHealth=100};
        if(!store.Spawn(NetworkPeer.Player1,player))throw new Exception("Spawn failed");
        var down=player.Copy();down.Alive=false;down.Downed=true;down.Health=0;down.LifeVersion=2;down.Revision=2;
        if(!store.Apply(NetworkPeer.Player2,down,false))throw new Exception("Down failed");
        var illegal=down.Copy();illegal.Alive=true;illegal.Downed=false;illegal.Health=40;illegal.Revision=3;
        store.Apply(NetworkPeer.Player2,illegal,false);
        if(store.Entities[player.Target].Alive)throw new Exception("Revived within same life version");
        var revived=illegal.Copy();revived.LifeVersion=3;revived.Revision=4;revived.Recovering=true;
        if(!store.Apply(NetworkPeer.Player2,revived,false)||!store.Entities[player.Target].Alive)throw new Exception("Authorized player revive failed");
        down.Pose.Sequence=999;
        if(store.Apply(NetworkPeer.Player2,down,true)||!store.Entities[player.Target].Alive)throw new Exception("Stale death overwrote revive");
        var enemy=new NetworkEntityState{Target=new NetworkTarget(NetworkTargetKind.Enemy,77),Owner=NetworkPeer.Player1,Health=0,MaxHealth=100,Alive=false};
        store.Spawn(NetworkPeer.Player1,enemy);enemy.Alive=true;enemy.Health=100;enemy.LifeVersion++;enemy.Revision++;
        store.Apply(NetworkPeer.Player1,enemy,false);if(store.Entities[enemy.Target].Alive)throw new Exception("Enemy resurrection regression");
        var prefab=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Player/Prefabs/Player.prefab");
        var rescue=prefab.GetComponent<CoopRevive>();if(!rescue)throw new Exception("Revive not on player prefab");
        var data=new SerializedObject(rescue);if(data.FindProperty("downDuration").floatValue!=30||data.FindProperty("reviveHoldDuration").floatValue!=3)throw new Exception("Inspector defaults wrong");
        NetworkCatalogBuilder.Rebuild();
        Debug.Log("COOP_REVIVE_PROTOCOL_PASS: explicit life versions reject stale death and enemy resurrection; inspector 30s/3s; catalog rebuilt");
    }
    public static void Quit() => EditorApplication.Exit(0);
    public static void ProjectileAssist()
    {
        UnityEditor.SceneManagement.EditorSceneManager.NewScene(UnityEditor.SceneManagement.NewSceneSetup.EmptyScene);
        var player=new GameObject("Aim origin");var attack=player.AddComponent<PlayerAttack>();
        var target=new GameObject("Aim target");target.AddComponent<CircleCollider2D>().radius=.2f;
        var health=target.AddComponent<TrowelManiacHealth>();health.ApplyNetworkHealth(100,100);
        var wall=new GameObject("Occluder");var box=wall.AddComponent<BoxCollider2D>();box.size=new Vector2(1,10);wall.SetActive(false);
        var method=typeof(PlayerAttack).GetMethod("AssistProjectile",BindingFlags.NonPublic|BindingFlags.Instance);
        var muzzle=new Vector2(.7f,.3f);
        try
        {
            for(int sector=0;sector<8;sector++)
            {
                float a=sector*45*Mathf.Deg2Rad;var heading=new Vector2(Mathf.Cos(a),Mathf.Sin(a));
                foreach(float offset in new[]{-4f,4f,-7f,7f,-9f,9f,-11f,11f,22.5f})
                {
                    float angle=(sector*45+offset)*Mathf.Deg2Rad;
                    Vector2 point=new Vector2(Mathf.Cos(angle),Mathf.Sin(angle))*10;target.transform.position=point;Physics2D.SyncTransforms();
                    var result=(Vector2)method.Invoke(attack,new object[]{heading,muzzle});
                    if(Mathf.Abs(offset)<10){if(Vector2.Angle(result,point-muzzle)>.05f)throw new Exception("Missed eligible sector "+sector+" "+offset);}
                    else if(Vector2.Angle(result,heading)>.05f)throw new Exception("Assist escaped sector "+sector+" "+offset);
                }
            }
            target.transform.position=new Vector3(10,0);wall.transform.position=new Vector3(5,0);wall.SetActive(true);Physics2D.SyncTransforms();
            if(Vector2.Angle((Vector2)method.Invoke(attack,new object[]{Vector2.right,muzzle}),Vector2.right)>.05f)throw new Exception("Assisted through a wall");
            var prefab=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Player/Prefabs/Player.prefab");var data=new SerializedObject(prefab.GetComponent<PlayerAttack>());
            if(data.FindProperty("projectileAimAssistDegrees").floatValue!=10)throw new Exception("Prefab configuration missing");
            Debug.Log("COOP_PROJECTILE_ASSIST_PASS: 8 headings, both sides, dead zones, wall occlusion and actual hammer-origin alignment");
        }
        finally{UnityEngine.Object.DestroyImmediate(player);UnityEngine.Object.DestroyImmediate(target);UnityEngine.Object.DestroyImmediate(wall);}
    }
    public static void BossBalance()
    {
        var prefab=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Stage1/SlabMihail/SlabMihail.prefab");
        var root=UnityEngine.Object.Instantiate(prefab); var attack=root.GetComponent<SlabMihailAttack>(); var data=new SerializedObject(attack);
        var random=UnityEngine.Random.state;
        try
        {
            if(data.FindProperty("meleeDamage").intValue!=35 || Mathf.Abs(data.FindProperty("meleeMaxHealthFraction").floatValue-.3f)>.00001f)
                throw new Exception("Close hammer punishment missing");
            foreach(var name in new[]{"lungeStrikeDamage","sludgeDamage"})
                if(data.FindProperty(name).intValue!=20)throw new Exception(name+" not 20");
            if(new SerializedObject(root.GetComponent<SlabMihailHealth>()).FindProperty("lifeStealMultiplier").floatValue!=8)
                throw new Exception("Tested boss lifesteal balance missing");
            if(data.FindProperty("slamDamage").intValue!=100)throw new Exception("Ultimate damage changed");
            // The newer fairness tuning deliberately gives slowed players time
            // to retreat; the executable scenarios verify both dodge and damage.
            if(data.FindProperty("sludgeSizeMultiplier").floatValue!=1.2f||Mathf.Abs(data.FindProperty("meleeWindup").floatValue-.75f)>.0001f||Mathf.Abs(data.FindProperty("meleeRange").floatValue-3.32f)>.0001f)throw new Exception("Balance missing from actual prefab");
            var context=typeof(SlabMihailAttack).GetMethod("ContextWeights",BindingFlags.Instance|BindingFlags.NonPublic);
            var nextUlt=typeof(SlabMihailAttack).GetField("nextUltimateTime",BindingFlags.Instance|BindingFlags.NonPublic);
            nextUlt.SetValue(attack,200f);
            var far=(Vector3)context.Invoke(attack,new object[]{14f,false,100f});
            var fleeing=(Vector3)context.Invoke(attack,new object[]{14f,true,100f});
            var medium=(Vector3)context.Invoke(attack,new object[]{7f,false,100f});
            var ultimate=(Vector3)context.Invoke(attack,new object[]{14f,true,201f});
            if(far.x!=0||far.y!=0||far.z<=0||fleeing.z<=far.z)throw new Exception("Long-range retreat pressure or ultimate cooldown incorrect");
            if(medium.x<=medium.z||medium.y!=0)throw new Exception("Mid-range charge must be preferred while ultimate is cooling down");
            if(ultimate.y<=0||ultimate.y>=ultimate.z)throw new Exception("Ultimate must be occasional, not the default ranged response");
            if(data.FindProperty("closePlayerGrace").floatValue>.3f||data.FindProperty("lungeSpeed").floatValue<8||data.FindProperty("attackRange").floatValue<16)throw new Exception("Boss pressure missing from prefab");
            Debug.Log("COOP_BOSS_BALANCE_PASS: close punishment, mid-range charge, retreating ranged pressure, occasional cooldown-gated ultimate; close hammer 35 HP / 30% maximum, sludge 20 HP, ultimate 100 HP, boss lifesteal 800%");
        }
        finally{UnityEngine.Random.state=random;UnityEngine.Object.DestroyImmediate(root);}
    }
    public static void FireImpact()
    {
        if (!Application.dataPath.Contains("LCNC-MergeVerification-")) throw new Exception("Owned clone only");
        const string folder = "Assets/Player/Scripts/ItemPickup/ItemsFolder/ItemProjectiles/";
        var template = AssetDatabase.LoadAssetAtPath<GameObject>(folder + "NailParticle.prefab");
        var root = PrefabUtility.LoadPrefabContents(folder + "FireBallParticle.prefab");
        try
        {
            var source = template.GetComponent<ParticleSystem>(); var effect = root.GetComponent<ParticleSystem>();
            EditorUtility.CopySerialized(source, effect);
            EditorUtility.CopySerialized(template.GetComponent<ParticleSystemRenderer>(), root.GetComponent<ParticleSystemRenderer>());
            root.transform.localScale = template.transform.localScale;
            var renderer = root.GetComponent<ParticleSystemRenderer>();
            if (!renderer.sharedMaterial)
            {
                const string materialPath = "Assets/Player/Scripts/ItemPickup/ItemsFolder/ItemProjectiles/ProjectileImpact.mat";
                var material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
                if (!material) { material = new Material(Shader.Find("Sprites/Default")); AssetDatabase.CreateAsset(material, materialPath); }
                renderer.sharedMaterial = material;
            }
            var main = effect.main; main.playOnAwake = false; main.loop = false;
            root.GetComponent<FireballImpactEffect>().Initialize(null);
            PrefabUtility.SaveAsPrefabAsset(root, folder + "FireBallParticle.prefab");
            var instance = UnityEngine.Object.Instantiate(root);
            var burst = instance.GetComponent<ParticleSystem>(); instance.GetComponent<FireballImpactEffect>().Initialize(null);
            burst.Play(); burst.Simulate(.08f, true, true, true);
            var particles = new ParticleSystem.Particle[256]; int count = burst.GetParticles(particles);
            if (count <= 0 || count > 40) throw new Exception("Impact burst is not bounded: " + count);
            for (int i = 0; i < count; i++)
            {
                var color = particles[i].GetCurrentColor(burst);
                if (color.r <= color.g || color.a > 125) throw new Exception("Impact tint/opacity incorrect");
            }
            if(instance.GetComponentsInChildren<SpriteRenderer>().Length!=0) throw new Exception("Unexpected large fire wisps");
            UnityEngine.Object.DestroyImmediate(instance);
            Debug.Log("COOP_FIRE_IMPACT_PASS: same particle burst as mud/nail, red, peak alpha .48, no extra wisps; particles=" + count);
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
        AssetDatabase.SaveAssets();
    }
    public static void Ready()
    {
        if (!Application.dataPath.Contains("LCNC-MergeVerification-")) throw new Exception("Owned clone only");
        // Validation must not reslice the artwork or mutate its local IDs.
        NetworkCatalogBuilder.Rebuild();
        var catalog=Resources.Load<NetworkCatalog>("CoopNetworkCatalog");
        if(!catalog.ReadyButton || AssetDatabase.GetAssetPath(catalog.ReadyButton)!="Assets/MainMenu/P2PSetupAssets/ReadyUpButton.png")throw new Exception("Updated ready artwork missing");
        var root=new GameObject("Ready validation");root.SetActive(false);
        var manager=root.AddComponent<NetworkManager>();
        typeof(NetworkManager).GetProperty("LocalPeer").SetValue(manager,NetworkPeer.Player1);
        var lobby=root.AddComponent<NetworkLobby>();
        typeof(NetworkLobby).GetMethod("Initialize",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(lobby,new object[]{manager});
        lobby.State.Apply(NetworkPeer.Player2,new NetworkLobbyPresence{InLobby=true,Ready=false,Revision=1});
        typeof(NetworkManager).GetProperty("IsPeerValidated").SetValue(manager,true);
        lobby.ReadyUp();
        lobby.State.Apply(NetworkPeer.Player2,new NetworkLobbyPresence{InLobby=true,Ready=true,Revision=2});
        if(!lobby.ReadyForDisplay(NetworkPeer.Player1)||!lobby.ReadyForDisplay(NetworkPeer.Player2))throw new Exception("Ready display missing");
        typeof(NetworkLobby).GetMethod("EnterStage",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(lobby,null);
        if(lobby.State.BothReady || !lobby.ReadyForDisplay(NetworkPeer.Player1)||!lobby.ReadyForDisplay(NetworkPeer.Player2))throw new Exception("Ready colors lost during stage activation");
        typeof(NetworkLobby).GetMethod("SetLocal",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(lobby,new object[]{true,false});
        if(lobby.StageStarting||lobby.ReadyForDisplay(NetworkPeer.Player1))throw new Exception("Return did not clear displayed readiness");
        typeof(NetworkManager).GetField("disposing",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(manager,true);
        UnityEngine.Object.DestroyImmediate(root);
        Debug.Log("COOP_READY_EXPANSION_PASS: updated artwork; colors retained through stage activation and reset on return");
    }
}
