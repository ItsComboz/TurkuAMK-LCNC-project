using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace HorsingAround.Networking
{
    /// <summary>A local-only, non-intercepting overlay, styled like the item cards.</summary>
    [DefaultExecutionOrder(20001)]
    public sealed class RevivePromptView : MonoBehaviour
    {
        [SerializeField, Range(.25f, 1)] private float textPixelFraction = .5f;
        [SerializeField, Range(.5f, 4)] private float titleBoldWeight = 2.2f;
        private Transform anchor;
        private RectTransform root, panel;
        private Canvas canvas;
        private CanvasGroup opacity;
        private TextMeshProUGUI title, detail;
        private ReviveProgressRing ring;
        private float height, fadeIn, fadeOut;
        private bool visible;
        private readonly System.Collections.Generic.List<Material> textMaterials = new();
        public float Visibility => opacity ? opacity.alpha : 0;
        public bool IsDownNotice { get; private set; }
        public float DisplayedProgress => ring ? ring.Progress : 0;
        public static RevivePromptView Create(Scene scene, Transform follow, float offset, float enter, float exit)
        {
            var go = new GameObject("Local rescue prompt", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(CanvasGroup));
            SceneManager.MoveGameObjectToScene(go, scene);
            var view = go.AddComponent<RevivePromptView>();
            view.root = go.GetComponent<RectTransform>(); view.anchor = follow; view.height = offset; view.fadeIn = enter; view.fadeOut = exit;
            view.canvas = go.GetComponent<Canvas>(); view.canvas.renderMode = RenderMode.ScreenSpaceOverlay; view.canvas.sortingOrder = 32520;
            var scaler = go.GetComponent<CanvasScaler>(); scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920,1080); scaler.matchWidthOrHeight = .5f;
            view.opacity = go.GetComponent<CanvasGroup>(); view.opacity.alpha = 0; view.opacity.blocksRaycasts = view.opacity.interactable = false;
            view.panel = new GameObject("Rescue card",typeof(RectTransform),typeof(Image)).GetComponent<RectTransform>(); view.panel.SetParent(view.root,false);
            view.panel.sizeDelta = new Vector2(240,78); var background=view.panel.GetComponent<Image>(); background.color=new Color(.055f,.05f,.045f,.8f); background.raycastTarget=false;
            var outline=view.panel.gameObject.AddComponent<Outline>(); outline.effectColor=new Color(.4f,.31f,.18f,.6f);outline.effectDistance=new Vector2(1,-1);
            view.title = view.Text("Title",24,new Vector2(18,12),new Vector2(204,28));
            view.title.fontSharedMaterial.SetFloat("_WeightBold",view.titleBoldWeight);
            view.detail = view.Text("Detail",18,new Vector2(12,43),new Vector2(216,24));
            var ringRoot=new GameObject("Hold E",typeof(RectTransform),typeof(CanvasRenderer),typeof(ReviveProgressRing)).GetComponent<RectTransform>(); ringRoot.SetParent(view.panel,false);
            ringRoot.anchorMin=ringRoot.anchorMax=new Vector2(0,.5f); ringRoot.anchoredPosition=new Vector2(38,0);ringRoot.sizeDelta=new Vector2(40,40);
            view.ring=ringRoot.GetComponent<ReviveProgressRing>();view.ring.raycastTarget=false;
            var key=view.Text("Key",23,Vector2.zero,new Vector2(40,40));key.rectTransform.SetParent(ringRoot,false);
            key.rectTransform.anchorMin=key.rectTransform.anchorMax=new Vector2(.5f,.5f);key.rectTransform.pivot=new Vector2(.5f,.5f);key.rectTransform.anchoredPosition=Vector2.zero;key.text="E";
            return view;
        }
        private TextMeshProUGUI Text(string name,float size,Vector2 offset,Vector2 dimensions)
        {
            var label=new GameObject(name,typeof(RectTransform),typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>(); label.transform.SetParent(panel,false);
            label.font=Resources.Load<TMP_FontAsset>("Fonts & Materials/LiberationSans SDF");label.fontSize=size;
            var shader=Shader.Find("UI/HorsingAround/ReadableText");
            if(shader)
            {
                var material=new Material(label.fontSharedMaterial){shader=shader,hideFlags=HideFlags.HideAndDontSave};
                material.mainTexture=label.font.atlasTexture;label.fontSharedMaterial=material;textMaterials.Add(material);
            }
            label.color=new Color(1,.93f,.78f,.95f);label.alignment=TextAlignmentOptions.Center;label.raycastTarget=false;
            label.rectTransform.anchorMin=label.rectTransform.anchorMax=new Vector2(0,1);label.rectTransform.pivot=new Vector2(0,1);
            label.rectTransform.anchoredPosition=new Vector2(offset.x,-offset.y);label.rectTransform.sizeDelta=dimensions;return label;
        }
        public void Set(bool show,bool downed,float seconds,float progress)
        {
            visible=show;
            if(!show)return; // Fade the existing message instead of switching its text during exit.
            IsDownNotice=downed;
            ring.gameObject.SetActive(!downed); detail.gameObject.SetActive(downed);
            title.text=downed?"DOWNED":"REVIVE";
            title.fontStyle=FontStyles.Bold;
            title.rectTransform.anchoredPosition=downed?new Vector2(18,-12):new Vector2(67,-25);
            title.rectTransform.sizeDelta=downed?new Vector2(204,28):new Vector2(160,28);
            if(downed)detail.text="Rescue window · "+Mathf.CeilToInt(seconds)+"s";
            ring.SetProgress(progress);
        }
        private void LateUpdate()
        {
            if(!anchor)visible=false;
            opacity.alpha=Mathf.MoveTowards(opacity.alpha,visible?1:0,Time.unscaledDeltaTime/Mathf.Max(.01f,visible?fadeIn:fadeOut));
            float pixels=Mathf.Max(1,GamePixelGridSettings.GetHudScreenPixelSize(Screen.width,Screen.height)*textPixelFraction);
            foreach(var material in textMaterials)material.SetFloat("_PixelSize",pixels);
            var camera=Camera.main;canvas.enabled=opacity.alpha>0&&camera;
            if(!canvas.enabled||!anchor)return;
            Vector3 screen=camera.WorldToScreenPoint(anchor.position+Vector3.up*height);
            if(screen.z<=0){canvas.enabled=false;return;}
            Camera uiCamera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(root,screen,uiCamera,out var point);
            point.x=Mathf.Clamp(point.x,-root.rect.width/2+panel.sizeDelta.x/2+8,root.rect.width/2-panel.sizeDelta.x/2-8);
            point.y=Mathf.Clamp(point.y,-root.rect.height/2+50,root.rect.height/2-50);
            panel.anchoredPosition=new Vector2(Mathf.Round(point.x),Mathf.Round(point.y));
        }
        private void OnDestroy(){foreach(var material in textMaterials)if(material)Destroy(material);}
    }

    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class ReviveProgressRing : MaskableGraphic
    {
        public float Progress { get; private set; }
        public void SetProgress(float value){value=Mathf.Clamp01(value);if(Mathf.Abs(value-Progress)<.001f)return;Progress=value;SetVerticesDirty();}
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();const int segments=64;float radius=Mathf.Min(rectTransform.rect.width,rectTransform.rect.height)*.48f;
            for(int i=0;i<segments;i++)
            {
                float a=(90-i*360f/segments)*Mathf.Deg2Rad,b=(90-(i+1)*360f/segments)*Mathf.Deg2Rad;
                var tint=(i+.5f)/segments<=Progress?new Color(1,.8f,.3f,.95f):new Color(.75f,.72f,.66f,.4f);
                int start=mesh.currentVertCount;
                mesh.AddVert(new Vector3(Mathf.Cos(a),Mathf.Sin(a))*radius,tint,Vector2.zero);
                mesh.AddVert(new Vector3(Mathf.Cos(b),Mathf.Sin(b))*radius,tint,Vector2.zero);
                mesh.AddVert(new Vector3(Mathf.Cos(b),Mathf.Sin(b))*(radius-3),tint,Vector2.zero);
                mesh.AddVert(new Vector3(Mathf.Cos(a),Mathf.Sin(a))*(radius-3),tint,Vector2.zero);
                mesh.AddTriangle(start,start+1,start+2);mesh.AddTriangle(start,start+2,start+3);
            }
        }
    }
}
