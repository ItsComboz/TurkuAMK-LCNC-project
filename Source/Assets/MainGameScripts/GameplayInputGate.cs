using System.Collections.Generic;
using UnityEngine;

/// <summary>Local modal UI can consume gameplay input without pausing a co-op world.</summary>
public static class GameplayInputGate
{
    private static readonly HashSet<Object> owners = new();
    public static bool IsBlocked => owners.Count > 0;
    public static void Acquire(Object owner) { if (owner) owners.Add(owner); }
    public static void Release(Object owner) => owners.Remove(owner);
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Reset() => owners.Clear();
}
