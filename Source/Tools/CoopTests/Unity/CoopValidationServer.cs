using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>Repeat native editor checks in an explicitly owned validation clone.</summary>
[InitializeOnLoad]
public static class CoopValidationServer
{
    static double next;
    static CoopValidationServer() { EditorApplication.update += Tick; }
    public static void Start()
    {
        if(!Application.dataPath.Contains("LCNC-MergeVerification-"))throw new Exception("Owned clone only");
        SessionState.SetBool("ExpansionValidationServer",true);
        File.WriteAllText("validation-ready.txt","ready");
    }
    static void Tick()
    {
        if(!SessionState.GetBool("ExpansionValidationServer",false)||EditorApplication.isCompiling||EditorApplication.isUpdating||EditorApplication.isPlayingOrWillChangePlaymode||EditorApplication.timeSinceStartup<next)return;
        next=EditorApplication.timeSinceStartup+.5;
        if(File.Exists("validation-refresh.txt")){File.Delete("validation-refresh.txt");AssetDatabase.Refresh();return;}
        if(!File.Exists("validation-command.txt"))return;
        string command=File.ReadAllText("validation-command.txt").Trim();File.Delete("validation-command.txt");
        try
        {
            int split=command.LastIndexOf('.');string name=command.Substring(0,split),method=command.Substring(split+1);
            var type=AppDomain.CurrentDomain.GetAssemblies().Select(a=>a.GetType(name)).FirstOrDefault(t=>t!=null);
            type.GetMethod(method,System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.Static).Invoke(null,null);
            File.WriteAllText("validation-result.txt","PASS "+command);
        }
        catch(Exception error){Debug.LogException(error);File.WriteAllText("validation-result.txt","FAIL "+command+" "+error.GetBaseException().Message);}
    }
}
