using System.Collections;
using HorsingAround.Networking;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.UI;

/// <summary>One field guide across menus and stages; pauses only a local single-player world.</summary>
[DefaultExecutionOrder(20002), DisallowMultipleComponent]
public sealed class PaperHelpMenu : MonoBehaviour
{
    [Header("Artwork and paper typography")]
    [SerializeField] private Sprite helpIcon;
    [SerializeField] private Sprite paperSprite;
    [SerializeField] private Font documentFont;
    [SerializeField] private Font keyFont;
    [SerializeField] private Shader textShader;
    [SerializeField] private Shader blurShader;
    [SerializeField] private Material iconMaterial;
    [Header("Responsive placement (1920 x 1080 reference)")]
    [SerializeField, Min(40)] private float iconHeight = 104;
    [SerializeField, Min(0)] private float edgePadding = 32;
    [SerializeField] private Vector2 paperSize = new Vector2(780,1170);
    [SerializeField, Min(.1f)] private float entranceDuration = .5f;
    [SerializeField, Min(.1f)] private float exitDuration = .22f;
    [Header("Paper sound")]
    [SerializeField] private AudioClip paperClick;
    [SerializeField, Range(0,1)] private float clickVolume = .55f;
    [SerializeField] private AudioClip paperSwoosh;
    [SerializeField, Range(0,1)] private float swooshVolume = .4f;
    [SerializeField, Min(0)] private float swooshStartTime = .95f;

    private static PaperHelpMenu instance;
    public static bool IsOpen => instance && instance.open;
    public bool OwnsPause => ownsPause;
    public Button HelpButton => helpButton;
    private bool open, closing, ownsPause;
    private float priorTimeScale, flight;
    private RectTransform root, icon, modal, paper;
    private RectTransform viewport;
    private Vector2 fittedSize;
    private float fittedScale;
    private bool fitted;
    private CanvasGroup paperOpacity;
    private Button helpButton;
    private Image dim;
    private RawImage backdrop, softenedBackdrop;
    private RenderTexture capturedFrame, softenedFrame;
    private Material blurMaterial, runtimeIconMaterial;
    private TMP_FontAsset bodyFont, labelsFont;
    private GameObject previousSelection;
    private MainMenuBackground menu;
    private P2PContractDialog contract;
    private PlayerHealthFunctionality cachedPlayer;
    private float nextPlayerSearch;
    private Coroutine motion;
    private static readonly Color Ink = new Color32(67,45,30,255);
    private static readonly Color Muted = new Color32(118,88,62,255);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatic() => instance = null;
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if(instance)return;
        var prefab=Resources.Load<GameObject>("PaperHelpMenu");
        if(prefab)Instantiate(prefab);
    }
    private void Awake()
    {
        if(instance&&instance!=this){Destroy(gameObject);return;}
        instance=this;DontDestroyOnLoad(gameObject);gameObject.name="Help field guide";
        if(!helpIcon||!paperSprite||!documentFont||!keyFont||!blurShader||!textShader)
        {Debug.LogError("Assign the Help icon, paper, fonts and shaders.",this);enabled=false;return;}
        // Bake the small English glyph set before the first paper flight, so
        // opening Help does not interrupt that animation with a cold font atlas.
        bodyFont=CreateFont(documentFont);labelsFont=CreateFont(keyFont);
        const string glyphs="ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789 /.-·:?";
        bodyFont.TryAddCharacters(glyphs);labelsFont.TryAddCharacters(glyphs);
        root=Rect("Help controls",transform);
        var canvas=root.gameObject.AddComponent<Canvas>();canvas.renderMode=RenderMode.ScreenSpaceOverlay;canvas.sortingOrder=32650;
        root.gameObject.AddComponent<GraphicRaycaster>();
        var scaler=root.gameObject.AddComponent<CanvasScaler>();scaler.uiScaleMode=CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution=new Vector2(1920,1080);scaler.matchWidthOrHeight=.5f;
        icon=Rect("Help Button",root);icon.anchorMin=icon.anchorMax=icon.pivot=Vector2.zero;
        icon.anchoredPosition=Vector2.one*edgePadding;icon.sizeDelta=new Vector2(iconHeight*helpIcon.rect.width/helpIcon.rect.height,iconHeight);
        var artwork=Rect("Artwork",icon);Stretch(artwork);var image=artwork.gameObject.AddComponent<Image>();image.sprite=helpIcon;image.preserveAspect=true;
        if(iconMaterial){runtimeIconMaterial=new Material(iconMaterial);runtimeIconMaterial.SetFloat("_PixelSize",1);runtimeIconMaterial.SetFloat("_OutlineWidth",0);image.material=runtimeIconMaterial;}
        helpButton=icon.gameObject.AddComponent<Button>();helpButton.targetGraphic=image;helpButton.transition=Selectable.Transition.None;
        helpButton.onClick.AddListener(Open);icon.gameObject.AddComponent<MainMenuButtonHover>().Configure(artwork);
        SceneManager.activeSceneChanged+=SceneChanged;CacheScene();
    }
    private void CacheScene()
    {
        menu=FindFirstObjectByType<MainMenuBackground>();contract=menu?menu.GetComponent<P2PContractDialog>():null;
        cachedPlayer=FindFirstObjectByType<PlayerHealthFunctionality>();nextPlayerSearch=0;
    }
    private void SceneChanged(Scene previous,Scene next){CloseImmediately();CacheScene();}
    private PlayerHealthFunctionality LocalPlayer()
    {
        var network=NetworkManager.Instance;
        if(network)return network.LocalPlayer?.GetComponent<PlayerHealthFunctionality>();
        if(!cachedPlayer&&Time.unscaledTime>=nextPlayerSearch){nextPlayerSearch=Time.unscaledTime+.25f;cachedPlayer=FindFirstObjectByType<PlayerHealthFunctionality>();}
        return cachedPlayer;
    }
    public void Open()
    {
        if(!isActiveAndEnabled||open||SceneTransition.IsTransitioning||PlayerDeathSequence.IsPlaying||(contract&&contract.IsOpen))return;
        var player=LocalPlayer();if(player&&SceneManager.GetActiveScene().path!=GameFlow.MainMenuScenePath&&player.CurrentHealth<=0)return;
        open=true;closing=false;GameplayInputGate.Acquire(this);
        previousSelection=EventSystem.current?EventSystem.current.currentSelectedGameObject:null;
        if(EventSystem.current)EventSystem.current.SetSelectedGameObject(null);
        if(menu)menu.SetMenuInputEnabled(false);
        player?.GetComponent<PlayerAttack>()?.CancelAttack();
        if(player&&player.TryGetComponent<Rigidbody2D>(out var body))body.linearVelocity=Vector2.zero;
        PauseSinglePlayer();MenuButtonClickSound.Play(paperClick,clickVolume);
        motion=StartCoroutine(Enter());
    }
    private void PauseSinglePlayer()
    {
        if(ownsPause||NetworkManager.InCoop||SceneManager.GetActiveScene().path==GameFlow.MainMenuScenePath)return;
        priorTimeScale=Time.timeScale;Time.timeScale=0;ownsPause=true;
    }
    private void Update()
    {
        if(helpButton)helpButton.interactable=!open&&!SceneTransition.IsTransitioning&&!PlayerDeathSequence.IsPlaying&&!(contract&&contract.IsOpen);
        if(!open)return;
        if(SceneTransition.IsTransitioning||PlayerDeathSequence.IsPlaying){CloseImmediately();return;}
        var player=LocalPlayer();
        if(player&&player.CurrentHealth<=0&&SceneManager.GetActiveScene().path!=GameFlow.MainMenuScenePath){Close();return;}
        PauseSinglePlayer();
        if(!closing&&Keyboard.current!=null&&Keyboard.current.escapeKey.wasPressedThisFrame)Close();
        if(!closing)FitPaper();
    }
    private IEnumerator Enter()
    {
        yield return Application.isBatchMode?null:new WaitForEndOfFrame();
        capturedFrame=new RenderTexture(Mathf.Max(1,Screen.width),Mathf.Max(1,Screen.height),0,RenderTextureFormat.ARGB32)
        {name="Help captured backdrop",filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp};capturedFrame.Create();
        ScreenCapture.CaptureScreenshotIntoRenderTexture(capturedFrame);
        BuildPaper();MenuButtonClickSound.PlayMotion(paperSwoosh,swooshVolume,entranceDuration,swooshStartTime);
        float started=Time.unscaledTime;
        while(Time.unscaledTime-started<entranceDuration){flight=(Time.unscaledTime-started)/entranceDuration;FitPaper();yield return null;}
        flight=1;FitPaper();paperOpacity.interactable=true;
        var close=paper.GetComponentInChildren<Button>();if(close&&EventSystem.current)EventSystem.current.SetSelectedGameObject(close.gameObject);
        motion=null;
    }
    private void BuildPaper()
    {
        if(!bodyFont){bodyFont=CreateFont(documentFont);labelsFont=CreateFont(keyFont);}
        modal=Rect("Help paper modal",root);Stretch(modal);
        var canvas=modal.gameObject.AddComponent<Canvas>();canvas.overrideSorting=true;canvas.sortingOrder=short.MaxValue;
        modal.gameObject.AddComponent<GraphicRaycaster>();
        var back=Rect("Captured world",modal);Stretch(back);backdrop=back.gameObject.AddComponent<RawImage>();backdrop.texture=capturedFrame;backdrop.raycastTarget=false;
        if(SystemInfo.graphicsUVStartsAtTop)backdrop.uvRect=new Rect(0,1,1,-1);
        BuildBlur();
        var soft=Rect("Soft focus",modal);Stretch(soft);softenedBackdrop=soft.gameObject.AddComponent<RawImage>();softenedBackdrop.texture=softenedFrame;softenedBackdrop.uvRect=backdrop.uvRect;softenedBackdrop.raycastTarget=false;
        var shade=Rect("Modal input shield",modal);Stretch(shade);dim=shade.gameObject.AddComponent<Image>();dim.color=Color.clear;
        viewport=Rect("Paper area",modal);Stretch(viewport);
        paper=Rect("Field guide paper",viewport);paper.anchorMin=paper.anchorMax=paper.pivot=new Vector2(.5f,.5f);paper.sizeDelta=paperSize;
        fitted=false;
        var image=paper.gameObject.AddComponent<Image>();image.sprite=paperSprite;image.preserveAspect=true;
        paperOpacity=paper.gameObject.AddComponent<CanvasGroup>();paperOpacity.interactable=false;
        Text("Field office","HORSING AROUND  /  FIELD GUIDE",160,94,460,26,16,true,Muted,labelsFont);
        Text("Help title","HELP",90,132,600,80,51,true);
        Text("Subtitle","Less paperwork. More horsepower.",90,212,600,38,25,false,Muted);
        Line(280);
        Text("Movement heading","Movement",90,309,600,48,32,true);
        for(int i=0;i<4;i++)Keycap("WASD"[i].ToString(),90+i*76,369,62);
        Text("Movement directions","W north · A west · S south · D east",90,438,600,38,23);
        Text("Diagonal movement","Combine two keys to move diagonally.",90,478,600,40,25);
        Line(530);
        Text("Attack heading","Attacks",90,552,600,48,32,true);
        Keycap("ARROW KEYS",90,609,290);
        Text("Attack instructions","Aim and swing in eight directions.\nCombine arrows for diagonal attacks.\nCollected weapons fire from your hammer.",90,679,600,110,25);
        Text("Rescue heading","Co-op rescue",90,798,600,46,30,true);
        var rescue=LocalPlayer()?.GetComponent<CoopRevive>();
        if(!rescue){var catalog=Resources.Load<NetworkCatalog>("CoopNetworkCatalog");if(catalog&&catalog.Player)rescue=catalog.Player.GetComponent<CoopRevive>();}
        float hold=rescue?rescue.HoldDuration:3,window=rescue?rescue.RescueWindow:30;
        Text("Rescue instructions",$"Hold E beside a downed partner for {hold:0.#} seconds.\nReach them within their {window:0.#}-second rescue window.",90,848,600,76,23);
        Text("Objective heading","Objective",90,940,600,46,30,true);
        Text("Objective","Clear a new escape route. Defeat the hostile pursuers and their leader, marked on your minimap.",90,987,600,96,23);
        Text("Small print",NetworkManager.InCoop?"Co-op stays live while you read.":ownsPause?"Game paused. Close this guide to continue.":"Stay wild. Leave no horse behind.",90,1090,600,32,20,false,Muted);
        PaperButton("X",660,88,40,36);
    }
    private void BuildBlur()
    {
        if(!blurMaterial)blurMaterial=new Material(blurShader){hideFlags=HideFlags.HideAndDontSave};
        float scale=Mathf.Min(1,270f/capturedFrame.height);int width=Mathf.Max(1,Mathf.RoundToInt(capturedFrame.width*scale)),height=Mathf.Max(1,Mathf.RoundToInt(capturedFrame.height*scale));
        var work=RenderTexture.GetTemporary(width,height,0,RenderTextureFormat.ARGB32);var horizontal=RenderTexture.GetTemporary(width,height,0,RenderTextureFormat.ARGB32);
        work.filterMode=horizontal.filterMode=FilterMode.Bilinear;
        if(!softenedFrame){softenedFrame=new RenderTexture(width,height,0,RenderTextureFormat.ARGB32){name="Help softened backdrop",filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp};softenedFrame.Create();}
        Graphics.Blit(capturedFrame,work);blurMaterial.SetVector("_Direction",new Vector4(1,0,0,0));Graphics.Blit(work,horizontal,blurMaterial);
        blurMaterial.SetVector("_Direction",new Vector4(0,1,0,0));Graphics.Blit(horizontal,softenedFrame,blurMaterial);
        RenderTexture.ReleaseTemporary(work);RenderTexture.ReleaseTemporary(horizontal);
    }
    private TMP_FontAsset CreateFont(Font source)
    {
        var font=TMP_FontAsset.CreateFontAsset(source,64,6,GlyphRenderMode.SDFAA,1024,1024);font.hideFlags=HideFlags.HideAndDontSave;
        font.material.shader=textShader;font.material.mainTexture=font.atlasTexture;font.material.SetFloat("_Sharpness",.18f);font.material.hideFlags=HideFlags.HideAndDontSave;return font;
    }
    private TextMeshProUGUI Text(string name,string value,float x,float y,float width,float height,float size,bool bold=false,Color? tint=null,TMP_FontAsset font=null)
    {
        var rect=Place(name,paper,x,y,width,height);var text=rect.gameObject.AddComponent<TextMeshProUGUI>();text.font=font?font:bodyFont;text.fontSize=size;
        text.fontStyle=bold?FontStyles.Bold:FontStyles.Normal;text.color=tint??Ink;text.raycastTarget=false;text.richText=false;
        text.textWrappingMode=TextWrappingModes.Normal;text.overflowMode=TextOverflowModes.Truncate;text.text=value;return text;
    }
    private void Keycap(string label,float x,float y,float width)
    {
        var rect=Place(label+" key",paper,x,y,width,52);var image=rect.gameObject.AddComponent<Image>();image.color=new Color(.32f,.22f,.13f,.08f);image.raycastTarget=false;
        var border=rect.gameObject.AddComponent<Outline>();border.effectDistance=new Vector2(1,-1);border.effectColor=new Color(.35f,.25f,.16f,.4f);
        var text=Text(label+" label",label,x,y+7,width,40,26,true,null,labelsFont);text.alignment=TextAlignmentOptions.Center;
    }
    private void Line(float y)
    {var rect=Place("Rule",paper,90,y,600,1);var image=rect.gameObject.AddComponent<Image>();image.raycastTarget=false;image.color=new Color32(135,99,65,105);}
    private void PaperButton(string caption,float x,float y,float width,float height)
    {
        var rect=Place("Close help",paper,x,y,width,height);var background=rect.gameObject.AddComponent<Image>();background.color=new Color(.4f,.3f,.2f,.09f);
        var button=rect.gameObject.AddComponent<Button>();button.targetGraphic=background;button.onClick.AddListener(Close);
        var text=Text("Close label",caption,x,y,width,height,24,true);text.alignment=TextAlignmentOptions.Center;
        rect.gameObject.AddComponent<MainMenuButtonHover>().Configure(text.rectTransform);
    }
    private void FitPaper()
    {
        if(!paper)return;var available=viewport.rect.size;float canvasScale=root.GetComponent<Canvas>().scaleFactor;
        if(flight>=1&&fitted&&fittedSize==available&&fittedScale==canvasScale)return;
        // Exactly the contract paper's whole-sheet fit and flight: no scrolling,
        // clipping viewport or independently moving content.
        float fit=Mathf.Max(.01f,Mathf.Min(available.x*.92f/paperSize.x,available.y*.94f/paperSize.y));
        float t=Mathf.Clamp01(flight),ease=1-Mathf.Pow(1-t,4);
        paper.localScale=Vector3.one*fit*Mathf.Lerp(.94f,1,ease);
        paper.anchoredPosition=new Vector2(Mathf.Lerp(-85,0,ease),Mathf.Lerp(available.y/2+paperSize.y*fit/2+60,0,ease)-Mathf.Sin(t*Mathf.PI)*9*(1-t));
        paper.localRotation=Quaternion.Euler(0,0,Mathf.Lerp(-16,-.65f,ease));paperOpacity.alpha=Mathf.SmoothStep(0,1,t*3);
        dim.color=new Color(.09f,.065f,.04f,.26f*Mathf.SmoothStep(0,1,t*2));softenedBackdrop.color=new Color(1,1,1,Mathf.SmoothStep(0,1,t*2));
        if(flight>=1){fitted=true;fittedSize=available;fittedScale=canvasScale;}
    }
    public void Close()
    {
        if(!open||closing)return;closing=true;if(motion!=null)StopCoroutine(motion);
        MenuButtonClickSound.Play(paperClick,clickVolume);motion=StartCoroutine(Leave());
    }
    private IEnumerator Leave()
    {
        if(paper)
        {
            MenuButtonClickSound.PlayMotion(paperSwoosh,swooshVolume,exitDuration,swooshStartTime);
            paperOpacity.interactable=false;var start=paper.anchoredPosition;float began=Time.unscaledTime;
            while(Time.unscaledTime-began<exitDuration)
            {
                float t=(Time.unscaledTime-began)/exitDuration,fade=1-Mathf.SmoothStep(0,1,t);
                paperOpacity.alpha=fade;paper.anchoredPosition=start+Vector2.up*80*t;paper.localRotation=Quaternion.Euler(0,0,Mathf.Lerp(-.65f,5,t));
                backdrop.color=softenedBackdrop.color=new Color(1,1,1,fade);dim.color=new Color(.09f,.065f,.04f,.26f*fade);yield return null;
            }
        }
        CloseImmediately();
    }
    private void CloseImmediately()
    {
        if(motion!=null)StopCoroutine(motion);motion=null;
        if(modal){modal.gameObject.SetActive(false);Destroy(modal.gameObject);}
        if(capturedFrame){capturedFrame.Release();Destroy(capturedFrame);}if(softenedFrame){softenedFrame.Release();Destroy(softenedFrame);}if(blurMaterial)Destroy(blurMaterial);
        modal=paper=null;capturedFrame=softenedFrame=null;blurMaterial=null;
        if(ownsPause){Time.timeScale=priorTimeScale;ownsPause=false;}
        GameplayInputGate.Release(this);open=closing=false;
        if(menu)menu.SetMenuInputEnabled(true);
        if(EventSystem.current&&previousSelection)EventSystem.current.SetSelectedGameObject(previousSelection);previousSelection=null;
    }
    private static RectTransform Rect(string name,Transform parent)
    {var rect=new GameObject(name,typeof(RectTransform)).GetComponent<RectTransform>();rect.SetParent(parent,false);return rect;}
    private static void Stretch(RectTransform rect){rect.anchorMin=Vector2.zero;rect.anchorMax=Vector2.one;rect.sizeDelta=Vector2.zero;rect.anchoredPosition=Vector2.zero;}
    private static RectTransform Place(string name,Transform parent,float x,float y,float width,float height)
    {var rect=Rect(name,parent);rect.anchorMin=rect.anchorMax=new Vector2(0,1);rect.pivot=new Vector2(0,1);rect.anchoredPosition=new Vector2(x,-y);rect.sizeDelta=new Vector2(width,height);return rect;}
    private void OnDisable()=>CloseImmediately();
    private void OnDestroy()
    {
        SceneManager.activeSceneChanged-=SceneChanged;CloseImmediately();if(root)Destroy(root.gameObject);if(runtimeIconMaterial)Destroy(runtimeIconMaterial);
        ReleaseFont(bodyFont);ReleaseFont(labelsFont);if(instance==this)instance=null;
    }
    private static void ReleaseFont(TMP_FontAsset font)
    {if(!font)return;if(font.material)Destroy(font.material);foreach(var texture in font.atlasTextures)if(texture)Destroy(texture);Destroy(font);}
}
