using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;

/// <summary>Owns UI actions locally so unloading another EventSystem cannot dispose them.</summary>
[DisallowMultipleComponent, RequireComponent(typeof(EventSystem), typeof(InputSystemUIInputModule))]
public sealed class GameUIInput : MonoBehaviour
{
    private DefaultInputActions actions;
    private readonly List<InputActionReference> references = new List<InputActionReference>();

    public static void Ensure(EventSystem events)
    {
        if (events && !events.GetComponent<GameUIInput>()) events.gameObject.AddComponent<GameUIInput>();
    }

    private void Awake()
    {
        var module = GetComponent<InputSystemUIInputModule>();
        bool enabledBefore = module.enabled;
        module.enabled = false;
        // InputSystemUIInputModule's static defaults are disposed whenever ANY
        // module using them is disabled. Never share that runtime-owned asset.
        actions = new DefaultInputActions();
        module.actionsAsset = actions.asset;
        module.point = Reference(actions.UI.Point);
        module.leftClick = Reference(actions.UI.Click);
        module.rightClick = Reference(actions.UI.RightClick);
        module.middleClick = Reference(actions.UI.MiddleClick);
        module.move = Reference(actions.UI.Navigate);
        module.submit = Reference(actions.UI.Submit);
        module.cancel = Reference(actions.UI.Cancel);
        module.scrollWheel = Reference(actions.UI.ScrollWheel);
        module.trackedDevicePosition = Reference(actions.UI.TrackedDevicePosition);
        module.trackedDeviceOrientation = Reference(actions.UI.TrackedDeviceOrientation);
        module.enabled = enabledBefore;
    }

    private InputActionReference Reference(InputAction action)
    {
        var reference = InputActionReference.Create(action);
        references.Add(reference);
        return reference;
    }

    private void OnDestroy()
    {
        // Disconnect callbacks before releasing this module's private actions.
        var module = GetComponent<InputSystemUIInputModule>();
        if (module) module.enabled = false;
        foreach (var reference in references) if (reference) Destroy(reference);
        references.Clear();
        actions?.Dispose();
        actions = null;
    }
}
