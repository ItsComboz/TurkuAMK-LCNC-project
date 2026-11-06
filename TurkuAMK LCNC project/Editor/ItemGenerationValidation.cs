// Local-only validation: copy into an isolated project's Assets/Editor and
// run -executeMethod ItemGenerationValidation.Run.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

[InitializeOnLoad]
public static class ItemGenerationValidation
{
    static bool finished;
    static ItemGenerationValidation(){EditorApplication.playModeStateChanged+=Changed;}
    public static void Run()
    {
        SessionState.SetBool("ItemGenerationValidation",true);Application.logMessageReceived+=Log;
        double deadline=EditorApplication.timeSinceStartup+100;
        EditorApplication.update+=()=>{if(!finished && EditorApplication.timeSinceStartup>deadline)Finish(false,"Timeout");};
        EditorSceneManager.OpenScene(GameFlow.FirstStageScenePath);
        EditorSceneManager.playModeStartScene=AssetDatabase.LoadAssetAtPath<SceneAsset>(GameFlow.FirstStageScenePath);
        EditorApplication.EnterPlaymode();
    }
    static void Changed(PlayModeStateChange state)
    {
        if(state==PlayModeStateChange.EnteredPlayMode && SessionState.GetBool("ItemGenerationValidation",false))
            new GameObject("Item generation validation").AddComponent<ItemGenerationRunner>();
    }
    static void Log(string message,string stack,LogType type)
    {
        if(type!=LogType.Error && type!=LogType.Exception && type!=LogType.Assert)return;
        if(message.StartsWith("Curl error 42:") || (message.StartsWith("ArgumentOutOfRangeException") && stack.Contains("UnityEditor.Search")))return;
        Finish(false,message+"\n"+stack);
    }
    public static void Finish(bool pass,string details)
    {
        if(finished)return;finished=true;SessionState.SetBool("ItemGenerationValidation",false);Application.logMessageReceived-=Log;
        Debug.Log((pass?"ITEM_GENERATION_VALIDATION_PASS: ":"ITEM_GENERATION_VALIDATION_FAIL: ")+details);EditorApplication.Exit(pass?0:1);
    }
}
public class ItemGenerationRunner:MonoBehaviour
{
    static readonly BindingFlags Fields=BindingFlags.NonPublic|BindingFlags.Instance;
    static void Set(object obj,string field,object value)=>obj.GetType().GetField(field,Fields).SetValue(obj,value);
    static void Check(bool condition,string detail){if(!condition)throw new Exception(detail);}
    static Vector2 Cell(MapGenerationLogic map,Vector3 position)
    {
        Vector3 p=map.transform.InverseTransformPoint(position);
        return new Vector2(p.x/map.TileSpacing+(map.MapSize-1)*.5f,p.y/map.TileSpacing+(map.MapSize-1)*.5f);
    }
    static ItemPedestal[] Pedestals(MapGenerationLogic map)=>map.GetComponentsInChildren<ItemPedestal>();
    IEnumerator Start()
    {
        Application.runInBackground=true;var test=Test();
        while(true)
        {
            object next;
            try{if(!test.MoveNext())yield break;next=test.Current;}
            catch(Exception e){ItemGenerationValidation.Finish(false,e.ToString());yield break;}
            yield return next;
        }
    }
    void Validate(MapGenerationLogic map,int minimum,int maximum)
    {
        var pedestals=Pedestals(map);var generator=map.GetComponent<ItemGenerationLogic>();
        Check(pedestals.Length>=minimum && pedestals.Length<=maximum,"Configured pedestal count: "+pedestals.Length);
        Check(generator.SpawnedItemCount==pedestals.Length,"Spawn count matches live hierarchy");
        var root=map.transform.Cast<Transform>().Single(t=>t.name=="Generated Map" && t.gameObject.activeSelf);
        Check(root.childCount-map.GetComponentsInChildren<TrowelManiacHealth>().Length-(root.Find("Generated Items")?1:0)==map.MapSize*map.MapSize,"Ground coverage unchanged");
        Check(map.GetComponentsInChildren<TrowelManiacHealth>().Length==map.MapSize*map.MapSize/10,"Enemy density preserved");
        var localPlayer=(Vector2)map.transform.InverseTransformPoint(map.PlayerSpawnPosition);
        foreach(var pedestal in pedestals)
        {
            var cell=Cell(map,pedestal.transform.position);int x=Mathf.RoundToInt(cell.x),y=Mathf.RoundToInt(cell.y);
            Check(x>=1 && x<map.MapSize-1 && y>=1 && y<map.MapSize-1 && !map.IsProtectedCell(x,y),"Border/reserved/safe-area exclusion");
            Vector2 local=map.transform.InverseTransformPoint(pedestal.transform.position);
            Check(Vector2.Distance(local,localPlayer)>=2*map.TileSpacing-.001f,"Player clearance");
            Check(pedestal.GetComponentInChildren<ItemPickup>(),"Pool creates a collectible on each pedestal");
            foreach(var other in pedestals)if(other!=pedestal)
                Check(Vector2.Distance(local,map.transform.InverseTransformPoint(other.transform.position))>=2.5f*map.TileSpacing-.001f,"Item spacing");
            foreach(var enemy in map.GetComponentsInChildren<TrowelManiacHealth>())
            {
                var enemyCell=Cell(map,enemy.transform.position);
                Check(Mathf.Abs(Mathf.RoundToInt(enemyCell.x)-x)>1 || Mathf.Abs(Mathf.RoundToInt(enemyCell.y)-y)>1,"Enemy spawn buffer around items");
            }
        }
    }
    IEnumerator Test()
    {
        yield return null;
        var map=FindObjectsByType<MapGenerationLogic>().Single();var generator=map.GetComponent<ItemGenerationLogic>();
        Check(generator,"Configured generator attached to map prefab");
        Validate(map,2,4);
        foreach(var renderer in Pedestals(map)[0].GetComponentsInChildren<SpriteRenderer>())
            Check(renderer.sharedMaterial,"Visible pedestal/item material on "+renderer.name);
        Capture(Pedestals(map)[0].transform.position);
        for(int seed=0;seed<24;seed++)
        {
            UnityEngine.Random.InitState(seed);map.GenerateMap();Validate(map,2,4);
            Check(map.transform.Cast<Transform>().Count(t=>t.name=="Generated Map" && t.gameObject.activeSelf)==1,"Regeneration has one active map");
            yield return null;
        }
        Set(generator,"minimumItems",3);Set(generator,"maximumItems",3);
        map.GenerateMap();Validate(map,3,3);

        var fire=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Player/Scripts/ItemPickup/FireDamagePickup.prefab");
        var pool=ScriptableObject.CreateInstance<ItemPoolDefinition>();
        Set(pool,"commonItems",new List<GameObject>{fire});Set(pool,"commonDropRatePercent",100f);
        Set(pool,"rareDropRatePercent",0f);Set(pool,"legendaryDropRatePercent",0f);Set(pool,"defaultItem",fire);
        Set(generator,"itemPoolOverride",pool);map.GenerateMap();Validate(map,3,3);
        Check(Pedestals(map).All(p=>p.GetComponentInChildren<ItemPickup>().name.StartsWith("FireDamagePickup")),"Override pool is assigned before any pedestal rolls");
        var collectible=Pedestals(map)[0].GetComponentInChildren<ItemPickup>();
        var player=FindObjectsByType<PlayerHealthFunctionality>().Single();
        typeof(ItemPickup).GetMethod("OnTriggerEnter2D",Fields).Invoke(collectible,new object[]{player.GetComponent<Collider2D>()});
        yield return null;Check(!collectible,"Generated item can be collected");

        Set(generator,"itemPoolOverride",null);map.transform.SetPositionAndRotation(new Vector3(1000,1000,0),Quaternion.Euler(0,0,31));
        map.transform.localScale=new Vector3(1.2f,.8f,1);map.GenerateMap();Validate(map,3,3);
        Set(generator,"minimumPlayerDistanceTiles",999f);map.GenerateMap();Validate(map,0,0);
        Set(generator,"minimumPlayerDistanceTiles",2f);
        var obstruction=new GameObject("Whole map obstruction").AddComponent<BoxCollider2D>();
        obstruction.transform.position=map.transform.position;obstruction.size=Vector2.one*1000;
        Physics2D.SyncTransforms();map.GenerateMap();Validate(map,0,0);
        obstruction.gameObject.SetActive(false);Destroy(obstruction.gameObject);
        Set(generator,"minimumItems",0);Set(generator,"maximumItems",0);map.GenerateMap();Validate(map,0,0);
        Set(generator,"minimumItems",2);Set(generator,"maximumItems",4);
        Set(map,"mapSize",1);map.GenerateMap();Validate(map,0,0);
        ItemGenerationValidation.Finish(true,"2-4 items over 24 seeds, exact count, 100 ground tiles/10 enemies, player/item spacing, protected corners, enemy buffers, collectible pool override, rotated/scaled map, obstructed/no-space/zero count/small map, regeneration cleanup");
    }
    void Capture(Vector3 point)
    {
        var camera=Camera.main;var follow=camera.GetComponent<CameraFollow>();follow.enabled=false;
        camera.transform.position=point+new Vector3(0,0,-10);camera.orthographicSize=3;
        var target=new RenderTexture(960,540,24);var previousTarget=camera.targetTexture;camera.targetTexture=target;camera.Render();
        var previous=RenderTexture.active;RenderTexture.active=target;var image=new Texture2D(960,540,TextureFormat.RGB24,false);
        image.ReadPixels(new Rect(0,0,960,540),0,0);image.Apply();
        System.IO.File.WriteAllBytes(System.IO.Path.Combine(Application.dataPath,"../generated-items-preview.png"),image.EncodeToPNG());
        RenderTexture.active=previous;camera.targetTexture=previousTarget;Destroy(image);target.Release();Destroy(target);follow.enabled=true;
    }
}
