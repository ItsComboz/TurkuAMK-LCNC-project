// Local-only validation. Copy into Assets/Editor in an isolated Unity project;
// run -executeMethod ItemSystemMergeValidation.Run without batchmode for scene transitions.
using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

[InitializeOnLoad]
public static class ItemSystemMergeValidation
{
    static bool finished;
    static ItemSystemMergeValidation(){EditorApplication.playModeStateChanged+=Changed;}
    public static void Run()
    {
        try
        {
            Check(GameFlow.MainMenuScenePath=="Assets/Scenes/MainMenu.unity" && EditorBuildSettings.scenes.Any(scene=>scene.enabled && scene.path==GameFlow.MainMenuScenePath),"Production main menu path enabled");
            var player=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Player/Prefabs/Player.prefab");
            Check(player.GetComponent<ItemSystem>() && player.GetComponent<PlayerDeathSequence>() && player.GetComponent<PlayerAnimator>() && player.GetComponent<ActorDepthSorting>() && player.GetComponent<SortingGroup>(),"Player keeps items, animation, death flow and depth sorting");
            var enemy=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/1Stage/TrowelManiac/TrowelManiac.prefab");
            Check(enemy.GetComponent<TrowelManiacHealth>() is IItemDamageable && enemy.GetComponent<ActorDepthSorting>(),"Enemy interface/depth sorting");
            var directions=new SerializedObject(enemy.GetComponent<TrowelManiacAnimator>()).FindProperty("directions");
            for(int i=0;i<8;i++)
            {
                var death=directions.GetArrayElementAtIndex(i).FindPropertyRelative("death");Check(death.arraySize==7,"Seven death frames");
                for(int j=0;j<7;j++)Check(death.GetArrayElementAtIndex(j).objectReferenceValue,"Death sprite reference");
            }
            foreach(var path in new[]{"Assets/Scenes/ItemsSetup.unity",GameFlow.FirstStageScenePath})
            {
                var preview=EditorSceneManager.OpenPreviewScene(path);
                try{foreach(var root in preview.GetRootGameObjects())foreach(var node in root.GetComponentsInChildren<Transform>(true))Check(GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(node.gameObject)==0,"No missing scripts in "+path);}
                finally{EditorSceneManager.ClosePreviewScene(preview);}
            }
            Application.logMessageReceived+=Log;
            SessionState.SetBool("ItemSystemMergeValidation",true);
            double deadline=EditorApplication.timeSinceStartup+100;
            EditorApplication.update+=()=>{if(!finished && EditorApplication.timeSinceStartup>deadline)Finish(false,"Timeout");};
            EditorSceneManager.OpenScene(GameFlow.FirstStageScenePath);
            EditorSceneManager.playModeStartScene=AssetDatabase.LoadAssetAtPath<SceneAsset>(GameFlow.FirstStageScenePath);
            EditorWindow.GetWindow(typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView")).Focus();
            EditorApplication.EnterPlaymode();
        }
        catch(Exception e){Finish(false,e.ToString());}
    }
    static void Changed(PlayModeStateChange state)
    {
        if(state==PlayModeStateChange.EnteredPlayMode && SessionState.GetBool("ItemSystemMergeValidation",false))
            new GameObject("Item merge validation").AddComponent<ItemSystemMergeRunner>();
    }
    static void Log(string message,string stack,LogType type)
    {
        if(type!=LogType.Error && type!=LogType.Exception && type!=LogType.Assert)return;
        if(message.StartsWith("Curl error 42:") || (message.StartsWith("ArgumentOutOfRangeException") && stack.Contains("UnityEditor.Search")))return;
        Finish(false,message+"\n"+stack);
    }
    public static void Check(bool value,string detail){if(!value)throw new Exception(detail);}
    public static void Finish(bool pass,string detail)
    {
        if(finished)return;finished=true;SessionState.SetBool("ItemSystemMergeValidation",false);
        Application.logMessageReceived-=Log;
        Debug.Log((pass?"ITEM_MERGE_VALIDATION_PASS: ":"ITEM_MERGE_VALIDATION_FAIL: ")+detail);
        EditorApplication.Exit(pass?0:1);
    }
}

public class ItemSystemMergeRunner:MonoBehaviour
{
    static readonly BindingFlags Flags=BindingFlags.NonPublic|BindingFlags.Instance;
    static void Set(object obj,string field,object value)=>obj.GetType().GetField(field,Flags).SetValue(obj,value);
    static void Invoke(object obj,string method,params object[] arguments)=>obj.GetType().GetMethod(method,Flags).Invoke(obj,arguments);
    static void Check(bool value,string detail)=>ItemSystemMergeValidation.Check(value,detail);
    static void Near(float actual,float expected,string detail)=>Check(Mathf.Abs(actual-expected)<.003f,detail+": actual="+actual+", expected="+expected);
    static void Place(TrowelManiacHealth enemy,Vector2 center)
    {
        var movement=enemy.GetComponent<TrowelManiacMovement>();
        Vector2 root=(Vector2)enemy.transform.position+center-movement.BodyCenter;
        enemy.transform.position=root;enemy.GetComponent<Rigidbody2D>().position=root;Physics2D.SyncTransforms();
    }
    IEnumerator Start()
    {
        DontDestroyOnLoad(gameObject);Application.runInBackground=true;
        var test=Test();
        while(true)
        {
            object current;
            try{if(!test.MoveNext())yield break;current=test.Current;}
            catch(Exception e){ItemSystemMergeValidation.Finish(false,e.ToString());yield break;}
            yield return current;
        }
    }
    IEnumerator Test()
    {
        yield return null;
        var health=FindObjectsByType<PlayerHealthFunctionality>().Single();
        var items=health.GetComponent<ItemSystem>();var attack=health.GetComponent<PlayerAttack>();var movement=health.GetComponent<PlayerMovement>();
        var playerCollider=health.GetComponent<Collider2D>();
        var enemies=FindObjectsByType<TrowelManiacHealth>();Check(enemies.Length==10,"Ten stage enemies");
        for(int i=0;i<enemies.Length;i++)
        {
            var enemyMove=enemies[i].GetComponent<TrowelManiacMovement>();Set(enemyMove,"autoFindPlayers",false);Set(enemyMove,"target",null);
            Place(enemies[i],new Vector2(200+i*5,200));
        }
        Near(health.CurrentHealth,100,"Initial player health");health.TakeDamage(40);
        yield return new WaitForSecondsRealtime(.65f);
        var hud=FindObjectsByType<StageHealthBar>().Single();
        var fill=hud.transform.Find("Stage health HUD (generated)/Player health/Empty health track/Health fill") as RectTransform;
        Near(fill.anchorMax.x,.6f,"HUD reflects merged float health");
        int initialDamage=attack.AttackDamage;float initialSpeed=movement.moveSpeed;
        Check(items.ApplyStatBoosts(5,1.25f,25.5f,false,0,12.5f),"Fractional stat upgrade");
        Near(health.MaxHealth,125.5f,"Fractional max health");Near(health.CurrentHealth,60,"No forced heal on max upgrade");
        health.Heal(.5f);Near(health.CurrentHealth,60.5f,"Fractional healing");
        Check(items.ApplyStatBoosts(3,.25f,.5f,true,2,7.5f),"Stacked upgrade and healing");
        Check(attack.AttackDamage==initialDamage+8,"Damage upgrades stack");Near(movement.moveSpeed,initialSpeed+1.5f,"Movement upgrades stack");
        Near(health.MaxHealth,126,"Max health stacks");Near(health.CurrentHealth,63,"Heal added max health and healing bonus");
        items.RegisterDamageDealt(1);Near(health.CurrentHealth,63.2f,"Fractional LifeSteal (20 percent)");
        yield return new WaitForSecondsRealtime(.65f);Near(fill.anchorMax.x,health.NormalizedHealth,"HUD uses upgraded denominator");

        var melee=enemies[0];Vector2 origin=playerCollider.bounds.center;
        Place(melee,origin+Vector2.right);
        var extra=new GameObject("Extra enemy collider");extra.transform.SetParent(melee.transform,false);extra.AddComponent<BoxCollider2D>().isTrigger=true;
        Physics2D.SyncTransforms();float hpBefore=health.CurrentHealth;int enemyBefore=melee.CurrentHealth;
        Invoke(attack,"Attack",Vector2.right);
        Check(melee.CurrentHealth==enemyBefore-attack.AttackDamage,"Melee hits damageable only once through multiple colliders");
        Near(health.CurrentHealth,hpBefore+attack.AttackDamage*.2f,"Melee LifeSteal credit");
        Place(melee,new Vector2(230,230));

        Check(items.EquipFireDamage(3,.05f,.15f,null) && items.EquipFireDamage(2,.05f,.15f,null),"Stack fire damage");
        Check(items.EquipPoisonDamage(4,.05f,.15f,null),"Equip poison damage");
        var dot=enemies[1];hpBefore=health.CurrentHealth;items.ApplyFireDamage(dot);items.ApplyPoisonDamage(dot);
        yield return new WaitForSecondsRealtime(.4f);
        Check(dot.CurrentHealth==73,"Fire and poison coexist for three ticks (27 damage)");Near(health.CurrentHealth,hpBefore+27*.2f,"DOT LifeSteal credit");
        yield return new WaitForSecondsRealtime(.15f);Check(dot.CurrentHealth==73,"Expired effects stop ticking");

        var dying=enemies[2];Check(dying.TakeItemDamage(97,dying.transform.position)==97,"Damage accounting");
        hpBefore=health.CurrentHealth;items.ApplyFireDamage(dying);items.ApplyPoisonDamage(dying);
        yield return new WaitForSecondsRealtime(.35f);
        Check(dying && !dying.IsAlive && dying.CurrentHealth==0,"DOT lethal hit retains corpse for animation");
        Check(dying.GetComponent<TrowelManiacAnimator>().IsDying && dying.GetComponent<TrowelManiacMovement>().IsDead,"Death animation and knockback state preserved");
        Check(!dying.GetComponent<TrowelManiacAttack>().enabled && dying.GetComponentsInChildren<Collider2D>().All(c=>!c.enabled),"Dying enemy cannot attack/block");
        Near(health.CurrentHealth,hpBefore+.6f,"DOT overkill credits remaining three health only");
        Check(dying.TakeItemDamage(999,dying.transform.position)==0,"Dead targets reject repeat damage");
        yield return new WaitForSecondsRealtime(.65f);
        var block=new MaterialPropertyBlock();dying.GetComponentInChildren<SpriteRenderer>().GetPropertyBlock(block);
        Check(block.GetFloat("_DeathBlur")>0 && block.GetFloat("_DeathFade")<1,"Corpse blur/fade preserved");
        yield return new WaitForSecondsRealtime(.7f);Check(!dying,"Corpse eventually removed");

        var projectilePrefab=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Player/Scripts/ItemPickup/ItemProjectile.prefab");
        var projectileTarget=enemies[3];origin=playerCollider.bounds.center;Place(projectileTarget,origin+Vector2.right*1.5f);
        hpBefore=health.CurrentHealth;Check(items.EquipProjectileWeapon(projectilePrefab,1000,8,.3f),"Equip timed projectile weapon");
        Check(items.TryFireProjectile(Vector2.right),"Launch projectile");
        yield return new WaitForSecondsRealtime(.45f);
        Check(projectileTarget && !projectileTarget.IsAlive && projectileTarget.GetComponent<TrowelManiacAnimator>().IsDying,"Projectile kills through enemy interface and keeps death animation");
        Near(health.CurrentHealth,hpBefore+20,"Projectile overkill credits 100 actual damage");
        Check(!items.HasProjectileWeapon && FindObjectsByType<ItemProjectile>().Length==0,"Timed weapon and projectile cleanup");

        var pickupPrefab=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Player/Scripts/ItemPickup/StatBoostPickup.prefab");
        var pickup=Instantiate(pickupPrefab,new Vector3(100,100,0),Quaternion.identity).GetComponent<ItemPickup>();
        var pickupSettings=new SerializedObject(pickup);
        int damageBonus=pickupSettings.FindProperty("damageBonus").intValue;
        float speedBonus=pickupSettings.FindProperty("movementSpeedBonus").floatValue;
        float maxBonus=pickupSettings.FindProperty("maxHealthBonus").floatValue;
        int damageBefore=attack.AttackDamage;float speedBefore=movement.moveSpeed,maxBefore=health.MaxHealth;
        Invoke(pickup,"OnTriggerEnter2D",playerCollider);Invoke(pickup,"OnTriggerEnter2D",playerCollider);
        Check(attack.AttackDamage==damageBefore+damageBonus,"Pickup applies only once");
        Near(movement.moveSpeed,speedBefore+speedBonus,"Pickup movement bonus");Near(health.MaxHealth,maxBefore+maxBonus,"Pickup max health bonus");
        yield return null;Check(!pickup,"Collected pickup removed");
        yield return new WaitForSecondsRealtime(.65f);Near(fill.anchorMax.x,health.NormalizedHealth,"HUD follows pickup and LifeSteal");

        health.TakeDamage(10000);Check(health.CurrentHealth==0 && PlayerDeathSequence.IsPlaying && Time.timeScale==0,"Original player death flow preserved");
        float dead=health.CurrentHealth;items.RegisterDamageDealt(1000);health.Heal(10);Near(health.CurrentHealth,dead,"LifeSteal cannot resurrect a dying player");
        double timeout=Time.unscaledTimeAsDouble+12;
        while((UnityEngine.SceneManagement.SceneManager.GetActiveScene().path!=GameFlow.MainMenuScenePath || SceneTransition.IsTransitioning) && Time.unscaledTimeAsDouble<timeout)yield return null;
        Check(UnityEngine.SceneManagement.SceneManager.GetActiveScene().path=="Assets/Scenes/MainMenu.unity" && !SceneTransition.IsTransitioning && Time.timeScale==1,"Five-second death return and blur transition to real MainMenu");
        ItemSystemMergeValidation.Finish(true,"Unity compile/prefabs; item stats, fractional healing/LifeSteal, health HUD, melee deduplication, stacked fire+poison, projectile and DOT lethal damage accounting, Trowel death/blur cleanup, one-time pickup and player Game Over return");
    }
}
