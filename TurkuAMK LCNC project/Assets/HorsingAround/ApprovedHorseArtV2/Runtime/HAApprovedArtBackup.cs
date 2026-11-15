using UnityEngine;

namespace HorsingAround.ApprovedArtV2
{
    // Stores rollback data only. Does not drive animation, input, physics or movement.
    [DisallowMultipleComponent, AddComponentMenu("")]
    public sealed class HAApprovedArtBackup : MonoBehaviour
    {
        [HideInInspector] public Animator targetAnimator;
        [HideInInspector] public SpriteRenderer targetRenderer;
        [HideInInspector] public RuntimeAnimatorController previousController;
        [HideInInspector] public RuntimeAnimatorController installedController;
        [HideInInspector] public Sprite previousSprite;
        [HideInInspector] public bool previousFlipX;
        [HideInInspector] public bool previousFlipY;
        [HideInInspector] public string generatedFolder;
    }
}
