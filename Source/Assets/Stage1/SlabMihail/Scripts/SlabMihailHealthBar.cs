using UnityEngine;
using UnityEngine.UI;

/// <summary>Bottom-centre boss HUD, visible for the same engagement state as Mihail's music.</summary>
[DisallowMultipleComponent, RequireComponent(typeof(SlabMihailMovement),typeof(SlabMihailHealth))]
public sealed class SlabMihailHealthBar : MonoBehaviour
{
    [Header("Artwork")]
    [SerializeField] private Sprite healthFrame;
    [SerializeField] private Material pixelArtMaterial;
    [Tooltip("Visible artwork bounds in original source pixels, bottom-left origin.")]
    [SerializeField] private Rect artworkPixels = new Rect(81,167,2010,413);
    [Tooltip("The fill extends slightly beneath the opaque inner rim.")]
    [SerializeField] private Rect fillPixels = new Rect(470,246,1552,166);
    [Header("Placement (1920 x 1080 reference canvas)")]
    [SerializeField, Min(1)] private float barWidth = 760;
    [SerializeField, Range(.1f,1)] private float maximumWidthFraction = .8f;
    [SerializeField, Min(1)] private float minimumReadableWidth = 320;
    [SerializeField, Min(0)] private float bottomPadding = 32;
    [SerializeField, Min(0)] private float controlGap = 16;
    [SerializeField] private int sortingOrder = short.MaxValue-3;
    [Header("Slide and health response (unscaled seconds)")]
    [SerializeField, Min(.01f)] private float entranceDuration = .4f;
    [SerializeField, Min(.01f)] private float exitDuration = .3f;
    [SerializeField, Min(0)] private float fillSmoothTime = .12f;
    [SerializeField] private Color fillColor = new Color(.8f,.08f,.055f,1);
    [SerializeField] private Color emptyColor = new Color(.075f,.035f,.025f,1);

    public float Visibility => visibility;
    public RectTransform FrameRect => bar;
    public float DisplayedHealth => displayedHealth;
    private SlabMihailMovement movement;
    private SlabMihailHealth health;
    private StagePresentation presentation;
    private StageQuitButton quitButton;
    private Canvas canvas;
    private RectTransform root,bar,track,fillRect;
    private CanvasGroup opacity;
    private Material runtimeMaterial;
    private Sprite croppedFrame;
    private float visibility,displayedHealth=1,fillVelocity,nextHudSearch;

    private void OnEnable()
    {
        if(!healthFrame)return;
        movement=GetComponent<SlabMihailMovement>();health=GetComponent<SlabMihailHealth>();
        Rect source=healthFrame.rect;
        Rect crop=Rect.MinMaxRect(Mathf.Clamp(artworkPixels.xMin,0,source.width-1),Mathf.Clamp(artworkPixels.yMin,0,source.height-1),
            Mathf.Clamp(artworkPixels.xMax,1,source.width),Mathf.Clamp(artworkPixels.yMax,1,source.height));
        croppedFrame=Sprite.Create(healthFrame.texture,new Rect(source.position+crop.position,crop.size),Vector2.one*.5f,
            healthFrame.pixelsPerUnit,0,SpriteMeshType.FullRect);
        croppedFrame.name="Mihail health frame (trimmed)";croppedFrame.hideFlags=HideFlags.HideAndDontSave;
        if(pixelArtMaterial)runtimeMaterial=new Material(pixelArtMaterial){hideFlags=HideFlags.HideAndDontSave};
        root=new GameObject("Mihail health HUD (generated)",typeof(RectTransform),typeof(Canvas),typeof(CanvasScaler)).GetComponent<RectTransform>();
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root.gameObject,gameObject.scene);
        int layer=LayerMask.NameToLayer("UI");root.gameObject.layer=layer<0?gameObject.layer:layer;
        canvas=root.GetComponent<Canvas>();canvas.renderMode=RenderMode.ScreenSpaceOverlay;canvas.sortingOrder=sortingOrder;
        var scaler=root.GetComponent<CanvasScaler>();scaler.uiScaleMode=CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution=new Vector2(1920,1080);scaler.screenMatchMode=CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight=.5f;
        bar=new GameObject("Slab Mihail health",typeof(RectTransform),typeof(CanvasGroup)).GetComponent<RectTransform>();
        bar.gameObject.layer=root.gameObject.layer;bar.SetParent(root,false);
        bar.anchorMin=bar.anchorMax=bar.pivot=new Vector2(.5f,0);
        opacity=bar.GetComponent<CanvasGroup>();opacity.blocksRaycasts=opacity.interactable=false;
        track=CreateImage("Empty boss health track",bar,emptyColor).rectTransform;
        track.anchorMin=(fillPixels.min-crop.min)/crop.size;track.anchorMax=(fillPixels.max-crop.min)/crop.size;
        track.offsetMin=track.offsetMax=Vector2.zero;
        fillRect=CreateImage("Red boss health fill",track,fillColor).rectTransform;
        var highlight=CreateImage("Fill highlight",fillRect,new Color(1,1,1,.13f)).rectTransform;
        highlight.anchorMin=new Vector2(0,.82f);
        var shade=CreateImage("Fill shadow",fillRect,new Color(0,0,0,.18f)).rectTransform;
        shade.anchorMax=new Vector2(1,.16f);
        var frame=CreateImage("Boss frame artwork",bar,Color.white);frame.sprite=croppedFrame;
        if(runtimeMaterial)frame.material=runtimeMaterial;
        visibility=0;displayedHealth=health.HealthNormalized;fillVelocity=0;
        Canvas.ForceUpdateCanvases();Fit();DrawFill();
    }
    private Image CreateImage(string label,RectTransform parent,Color color)
    {
        var image=new GameObject(label,typeof(RectTransform),typeof(Image)).GetComponent<Image>();
        image.gameObject.layer=root.gameObject.layer;image.rectTransform.SetParent(parent,false);
        image.rectTransform.anchorMin=Vector2.zero;image.rectTransform.anchorMax=Vector2.one;
        image.rectTransform.offsetMin=image.rectTransform.offsetMax=Vector2.zero;
        image.raycastTarget=false;image.color=color;return image;
    }
    private void LateUpdate()
    {
        if(!root)return;
        if(Time.unscaledTime>=nextHudSearch)
        {
            if(!presentation)presentation=FindAnyObjectByType<StagePresentation>();
            if(!quitButton)quitButton=FindAnyObjectByType<StageQuitButton>();
            nextHudSearch=Time.unscaledTime+.5f;
        }
        float target=health?health.HealthNormalized:0;
        if(visibility<=0){displayedHealth=target;fillVelocity=0;}
        else displayedHealth=fillSmoothTime>0?Mathf.SmoothDamp(displayedHealth,target,ref fillVelocity,fillSmoothTime,
            Mathf.Infinity,Time.unscaledDeltaTime):target;
        if(Mathf.Abs(displayedHealth-target)<.001f)displayedHealth=target;
        bool show=movement&&movement.IsEngaged&&health&&health.IsAlive&&!SceneTransition.IsTransitioning&&(!presentation||!presentation.IsExiting);
        visibility=Mathf.MoveTowards(visibility,show?1:0,Time.unscaledDeltaTime/(show?entranceDuration:exitDuration));
        Fit();DrawFill();
    }
    private void Fit()
    {
        Vector2 available=root.rect.size;
        float padding=Mathf.Min(bottomPadding,Mathf.Min(available.x,available.y)*.04f);
        float aspect=croppedFrame.rect.height/croppedFrame.rect.width;
        float width=Mathf.Max(1,Mathf.Min(barWidth,available.x*maximumWidthFraction,available.y*.2f/aspect));
        if(quitButton)
        {
            Vector2 occupied=quitButton.OccupiedScreenSize/Mathf.Max(.001f,canvas.scaleFactor);
            float space=available.x-2*(occupied.x+controlGap);
            if(space>=minimumReadableWidth)width=Mathf.Min(width,space);
            else padding=Mathf.Max(padding,occupied.y+controlGap);
        }
        bar.sizeDelta=new Vector2(width,width*aspect);
        float eased=visibility*visibility*visibility*(visibility*(visibility*6-15)+10);
        bar.anchoredPosition=new Vector2(0,Mathf.Lerp(-bar.sizeDelta.y-16,padding,eased));
        opacity.alpha=eased;
        if(runtimeMaterial)runtimeMaterial.SetFloat("_PixelSize",GamePixelGridSettings.ScreenPixelSize);
    }
    private void DrawFill()
    {
        float ratio=Mathf.Clamp01(displayedHealth);
        float width=track.rect.width*canvas.scaleFactor;
        float cell=Mathf.Max(1,GamePixelGridSettings.ScreenPixelSize);
        if(width>0&&ratio>0&&ratio<1)ratio=Mathf.Clamp01(Mathf.Round(ratio*width/cell)*cell/width);
        fillRect.anchorMax=new Vector2(ratio,1);
    }
    private void OnDisable()
    {
        if(root){root.gameObject.SetActive(false);Destroy(root.gameObject);}
        if(runtimeMaterial)Destroy(runtimeMaterial);
        if(croppedFrame)Destroy(croppedFrame);
        root=bar=track=fillRect=null;canvas=null;opacity=null;runtimeMaterial=null;croppedFrame=null;
        presentation=null;quitButton=null;visibility=0;
    }
}
