using System;
using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Serialization;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.UI;

/// <summary>A paper agreement over the existing menu; the signatures are real WebRTC invitations.</summary>
[DisallowMultipleComponent, RequireComponent(typeof(MainMenuBackground), typeof(P2PSession))]
public sealed class P2PContractDialog : MonoBehaviour
{
    [SerializeField] private Sprite paperSprite;
    [SerializeField] private Font documentFont;
    [SerializeField] private Font signatureFont;
    [SerializeField] private Shader textShader;
    [SerializeField] private Shader blurShader;
    [FormerlySerializedAs("woodClick")]
    [SerializeField] private AudioClip paperClick;
    [SerializeField, Range(0, 1)] private float clickVolume = .55f;
    [SerializeField] private AudioClip paperSwoosh;
    [SerializeField, Range(0, 1)] private float swooshVolume = .4f;
    [SerializeField, Min(0)] private float swooshStartTime = .95f;
    [SerializeField, Min(.01f)] private float turnDialogDuration = .18f;
    [SerializeField, Range(1, 1.1f)] private float iceButtonHoverScale = 1.02f;
    [SerializeField, Range(.75f, 1)] private float icePaperScale = .9f;

    private static readonly Color Ink = new Color32(67, 45, 30, 255);
    private static readonly Color Muted = new Color32(118, 88, 62, 255);
    private static readonly Color Rule = new Color32(135, 99, 65, 105);
    private static readonly Vector2 PaperSize = new Vector2(780, 1170);
    private P2PSession peer;
    private MainMenuBackground menu;
    private RectTransform modal, paper;
    private RawImage backdrop, softenedBackdrop;
    private Image dim;
    private CanvasGroup paperOpacity;
    private RenderTexture capturedFrame, softenedFrame;
    private Material blurMaterial;
    private TMP_FontAsset bodyFont, codeFont;
    private TMP_InputField localField, remoteField;
    private TextMeshProUGUI status, copyLabel, actionLabel, stamp;
    private Button copyButton, actionButton, pasteButton, restartButton;
    private GameObject previouslySelected;
    private bool host, busy, closing;
    private int revision;
    private float flightProgress;
    private double copiedUntil;
    private string hostDraft = "", guestDraft = "";
    private RectTransform turnOverlay, turnPaper;
    private CanvasGroup turnOpacity;
    private TMP_InputField turnField;
    private TextMeshProUGUI turnError;
    private Button turnButton;
    private TextMeshProUGUI requirementsText;
    private bool turnButtonFitted;
    private Coroutine turnAnimation;
    private float turnProgress;
    private bool turnClosing;
    private GameObject turnPreviousSelection;

    public bool IsOpen { get; private set; }
    public TMP_InputField PeerSignatureField => remoteField;
    public string LocalSignature => peer ? peer.LocalSignature : null;
    public bool IsTurnInputOpen => turnOverlay;
    public TMP_InputField TurnServersField => turnField;

    private void OnEnable()
    {
        peer = GetComponent<P2PSession>();
        menu = GetComponent<MainMenuBackground>();
        peer.Changed += Refresh;
    }

    public void OpenOffer() => Open(true);
    public void OpenAccept() => Open(false);

    private void Open(bool asHost)
    {
        if (!Application.isPlaying || IsOpen || SceneTransition.IsTransitioning) return;
        if (!paperSprite || !documentFont || !signatureFont || !blurShader || !textShader)
        {
            Debug.LogError("The P2P paper, fonts and shaders must be assigned.", this);
            return;
        }
        host = asHost;
        busy = closing = false;
        IsOpen = true;
        revision++;
        previouslySelected = EventSystem.current ? EventSystem.current.currentSelectedGameObject : null;
        if (EventSystem.current) EventSystem.current.SetSelectedGameObject(null);
        menu.SetMenuInputEnabled(false);
        StartCoroutine(Enter());
    }

    private IEnumerator Enter()
    {
        yield return Application.isBatchMode ? null : new WaitForEndOfFrame();
        capturedFrame = new RenderTexture(Mathf.Max(1, Screen.width), Mathf.Max(1, Screen.height), 0, RenderTextureFormat.ARGB32)
        {
            name = "P2P contract backdrop", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp
        };
        capturedFrame.Create();
        ScreenCapture.CaptureScreenshotIntoRenderTexture(capturedFrame);
        BuildPaper();
        bool sameRole = peer.Role == (host ? P2PSession.PeerRole.Player1 : P2PSession.PeerRole.Player2);
        if (!sameRole)
        {
            peer.Disconnect();
            remoteField.text = "";
        }
        if (host && string.IsNullOrEmpty(peer.LocalSignature)) GenerateOffer();
        else Refresh();

        MenuButtonClickSound.PlayMotion(paperSwoosh, swooshVolume, .75f, swooshStartTime);
        for (float t = 0; t < .65f; t += Mathf.Min(Time.unscaledDeltaTime, 1f / 30))
        {
            flightProgress = Mathf.Clamp01(t / .65f);
            FitPaper();
            yield return null;
        }
        flightProgress = 1;
        FitPaper();
        paperOpacity.interactable = true;
        if (!host && remoteField.interactable && EventSystem.current) EventSystem.current.SetSelectedGameObject(remoteField.gameObject);
    }

    private void BuildPaper()
    {
        if (!bodyFont)
        {
            bodyFont = CreateFont(documentFont);
            codeFont = CreateFont(signatureFont);
        }
        modal = Rect("P2P Contract Dialog", transform);
        modal.gameObject.hideFlags = HideFlags.DontSave;
        Stretch(modal);
        var canvas = modal.gameObject.AddComponent<Canvas>();
        canvas.overrideSorting = true;
        canvas.sortingOrder = 32000;
        modal.gameObject.AddComponent<GraphicRaycaster>();

        var back = Rect("Blurred menu", modal);
        Stretch(back);
        backdrop = back.gameObject.AddComponent<RawImage>();
        backdrop.texture = capturedFrame;
        if (SystemInfo.graphicsUVStartsAtTop) backdrop.uvRect = new Rect(0, 1, 1, -1);
        blurMaterial = new Material(blurShader) { hideFlags = HideFlags.HideAndDontSave };
        float sampleScale = Mathf.Min(1, 270f / capturedFrame.height);
        var work = RenderTexture.GetTemporary(Mathf.Max(1, Mathf.RoundToInt(capturedFrame.width * sampleScale)),
            Mathf.Max(1, Mathf.RoundToInt(capturedFrame.height * sampleScale)), 0, RenderTextureFormat.ARGB32);
        var horizontal = RenderTexture.GetTemporary(work.width, work.height, 0, RenderTextureFormat.ARGB32);
        work.filterMode = horizontal.filterMode = FilterMode.Bilinear;
        work.wrapMode = horizontal.wrapMode = TextureWrapMode.Clamp;
        softenedFrame = new RenderTexture(work.width, work.height, 0, RenderTextureFormat.ARGB32)
        { name = "P2P softened backdrop", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
        softenedFrame.Create();
        Graphics.Blit(capturedFrame, work);
        blurMaterial.SetVector("_Direction", new Vector4(1, 0, 0, 0));
        Graphics.Blit(work, horizontal, blurMaterial);
        blurMaterial.SetVector("_Direction", new Vector4(0, 1, 0, 0));
        Graphics.Blit(horizontal, softenedFrame, blurMaterial);
        RenderTexture.ReleaseTemporary(work);
        RenderTexture.ReleaseTemporary(horizontal);
        var soft = Rect("Soft focus", modal);
        Stretch(soft);
        softenedBackdrop = soft.gameObject.AddComponent<RawImage>();
        softenedBackdrop.texture = softenedFrame;
        softenedBackdrop.uvRect = backdrop.uvRect;
        softenedBackdrop.raycastTarget = false;
        var shade = Rect("Warm shade", modal);
        Stretch(shade);
        dim = shade.gameObject.AddComponent<Image>();
        dim.color = new Color(.09f, .065f, .04f, 0);

        paper = Rect("Agreement paper", modal);
        paper.sizeDelta = PaperSize;
        var image = paper.gameObject.AddComponent<Image>();
        image.sprite = paperSprite;
        image.preserveAspect = true;
        paperOpacity = paper.gameObject.AddComponent<CanvasGroup>();
        paperOpacity.interactable = false;

        Text("Field office", "HORSING AROUND  /  FIELD OFFICE", 160, 94, 460, 26, 16, true, Muted, codeFont);
        Text("Contract title", "Co-op Agreement", 86, 132, 610, 72, 51, true);
        Text("Contract subtitle", "A handshake between two willing troublemakers.", 90, 208, 600, 36, 24, false, Muted);
        Text("Player role", host ? "PLAYER 1  /  OFFER MAKER" : "PLAYER 2  /  OFFER RECEIVER", 90, 253, 600, 28, 16, true, Muted, codeFont);
        Line(90, 296, 600);
        Text("Flow instructions", host
            ? "You sign first. Send your offer to Player 2, then paste their returned signature below. Two signatures, one construction site."
            : "Player 1 signs first. Paste their offer below and add your countersignature. Send the answer back so they can seal the agreement.",
            90, 319, 600, 96, 24);
        Text("Requirements heading", "Before you sign", 90, 420, 600, 35, 25, true);
        requirementsText = Text("Requirements", "Make sure both devices are connected to the same Wi-Fi / local area network.", 90, 457, 600, 66, 24);
        if (host)
        {
            turnButton = PaperButton("Or paste ICE Servers JSON", 90, 496, 330, 30, OpenTurnServers, false, out _, 21);
            turnButton.GetComponent<MainMenuButtonHover>().SetHoverScale(iceButtonHoverScale);
        }
        Line(90, 539, 600);

        Text("First signature heading", host ? "01  YOUR SIGNATURE  /  PLAYER 1" : "01  THEIR OFFER  /  PLAYER 1", 90, 564, 600, 27, 15, true, Muted, codeFont);
        var first = Field(host ? "Player 1 offer" : "Paste Player 1 offer", 90, 601, 600, 108,
            host ? "Preparing your signature..." : "Paste Player 1's offer signature here...", host);
        Text("Second signature heading", host ? "02  THEIR ANSWER  /  PLAYER 2" : "02  YOUR COUNTERSIGNATURE  /  PLAYER 2", 90, 789, 600, 27, 15, true, Muted, codeFont);
        var second = Field(host ? "Paste Player 2 answer" : "Player 2 answer", 90, 826, 600, 108,
            host ? "Paste Player 2's answer signature here..." : "Your signature appears here after you sign.", !host);
        localField = host ? first : second;
        remoteField = host ? second : first;
        remoteField.text = host ? hostDraft : guestDraft;
        remoteField.onValueChanged.AddListener(_ => UpdateControls());

        float copyY = host ? 721 : 946;
        float pasteY = host ? 946 : 721;
        copyButton = PaperButton("Copy signature", 90, copyY, 204, 44, CopySignature, false, out copyLabel);
        pasteButton = PaperButton("Paste", 90, pasteY, 133, 44, PasteSignature, false, out _);
        Text("Transfer instructions", "Copy and send this to your peer\nthrough a chat app.", 315, copyY - 2, 375, 53, 20, false, Muted);
        actionButton = PaperButton(host ? "Seal agreement" : "Add my signature", host ? 404 : 257, pasteY,
            host ? 286 : 293, 44, SubmitSignature, true, out actionLabel);
        status = Text("Connection status", "", 90, 1017, 600, 62, 21, false, Muted);
        stamp = Text("Agreement stamp", "BOTH PLAYERS CONNECTED", 90, 1046, 600, 31, 22, true, new Color32(63, 101, 65, 255));
        stamp.alignment = TextAlignmentOptions.Center;
        stamp.gameObject.SetActive(false);
        Text("Small print", "No lawyers. Just horsepower.", 90, 1080, 310, 28, 20, false, Muted).fontStyle = FontStyles.Italic;
        restartButton = PaperButton("Start over", 430, 1076, 160, 32, RestartAgreement, false, out _);
        PaperButton("X", 660, 88, 40, 36, Close, false, out _);
        Refresh();
    }

    private TMP_FontAsset CreateFont(Font font)
    {
        var asset = TMP_FontAsset.CreateFontAsset(font, 64, 6, GlyphRenderMode.SDFAA, 1024, 1024);
        asset.hideFlags = HideFlags.HideAndDontSave;
        asset.material.shader = textShader;
        asset.material.SetFloat("_Sharpness", .18f);
        asset.material.hideFlags = HideFlags.HideAndDontSave;
        return asset;
    }

    private TMP_InputField Field(string name, float x, float y, float width, float height, string placeholder, bool readOnly, RectTransform parent = null)
    {
        var root = Place(name, parent ? parent : paper, x, y, width, height);
        var shade = root.gameObject.AddComponent<Image>();
        shade.color = new Color(.48f, .34f, .2f, .055f);
        var outline = root.gameObject.AddComponent<Outline>();
        outline.effectColor = Rule;
        outline.effectDistance = new Vector2(1, -1);
        var field = root.gameObject.AddComponent<TMP_InputField>();
        field.targetGraphic = shade;
        field.lineType = TMP_InputField.LineType.MultiLineNewline;
        field.readOnly = readOnly;
        field.characterLimit = 16000;
        field.customCaretColor = true;
        field.caretColor = Ink;
        field.caretWidth = 2;
        field.caretBlinkRate = .85f;
        field.selectionColor = new Color(.42f, .31f, .18f, .22f);
        var viewport = Place("Text viewport", root, 14, 10, width - 28, height - 20);
        viewport.gameObject.AddComponent<RectMask2D>();
        field.textViewport = viewport;
        var value = MakeText("Signature", viewport, "", 15, false, Ink, codeFont);
        Stretch(value.rectTransform);
        value.richText = false;
        value.textWrappingMode = TextWrappingModes.Normal;
        field.textComponent = value;
        var hint = MakeText("Placeholder", viewport, placeholder, 20, false, Muted, bodyFont);
        Stretch(hint.rectTransform);
        hint.fontStyle = FontStyles.Italic;
        field.placeholder = hint;
        root.gameObject.AddComponent<UIInputFieldCursor>();
        return field;
    }

    private Button PaperButton(string label, float x, float y, float width, float height, UnityEngine.Events.UnityAction clicked,
        bool primary, out TextMeshProUGUI caption, float fontSize = 23, RectTransform parent = null)
    {
        var root = Place(label + " button", parent ? parent : paper, x, y, width, height);
        var button = root.gameObject.AddComponent<Button>();
        var visual = Rect("Ink and paper", root);
        Stretch(visual);
        var image = visual.gameObject.AddComponent<Image>();
        image.color = primary ? new Color32(91, 60, 38, 255) : new Color32(213, 191, 157, 70);
        var border = visual.gameObject.AddComponent<Outline>();
        border.effectColor = new Color32(111, 77, 46, 145);
        border.effectDistance = new Vector2(1, -1);
        button.targetGraphic = image;
        button.transition = Selectable.Transition.ColorTint;
        var colors = button.colors;
        colors.highlightedColor = new Color(1.08f, 1.06f, 1.02f, 1);
        colors.pressedColor = new Color(.84f, .79f, .73f, 1);
        colors.disabledColor = new Color(.8f, .78f, .73f, .45f);
        colors.fadeDuration = .08f;
        button.colors = colors;
        caption = MakeText("Caption", visual, label, label == "X" ? 22 : fontSize, primary,
            primary ? new Color32(248, 236, 214, 255) : Ink, bodyFont);
        Stretch(caption.rectTransform);
        caption.alignment = TextAlignmentOptions.Center;
        button.onClick.AddListener(() => { MenuButtonClickSound.Play(paperClick, clickVolume); clicked(); });
        root.gameObject.AddComponent<MainMenuButtonHover>().Configure(visual);
        return button;
    }

    private TextMeshProUGUI Text(string name, string value, float x, float y, float width, float height, float size,
        bool bold = false, Color? color = null, TMP_FontAsset font = null, RectTransform parent = null)
    {
        var rect = Place(name, parent ? parent : paper, x, y, width, height);
        return MakeText(name, rect, value, size, bold, color ?? Ink, font ?? bodyFont, false);
    }

    private TextMeshProUGUI MakeText(string name, Transform parent, string value, float size, bool bold, Color color,
        TMP_FontAsset font, bool createChild = true)
    {
        var rect = createChild ? Rect(name, parent) : (RectTransform)parent;
        var text = rect.gameObject.AddComponent<TextMeshProUGUI>();
        text.font = font;
        text.fontSize = size;
        text.color = color;
        text.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
        text.textWrappingMode = TextWrappingModes.Normal;
        text.overflowMode = TextOverflowModes.Truncate;
        text.raycastTarget = false;
        text.richText = false;
        text.text = value;
        return text;
    }

    private void Line(float x, float y, float width)
    {
        var image = Place("Ink rule", paper, x, y, width, 1).gameObject.AddComponent<Image>();
        image.color = Rule;
        image.raycastTarget = false;
    }

    private static RectTransform Rect(string name, Transform parent)
    {
        var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
        rect.gameObject.layer = parent.gameObject.layer;
        return rect;
    }

    private static RectTransform Place(string name, Transform parent, float x, float y, float width, float height)
    {
        var rect = Rect(name, parent);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
        rect.anchoredPosition = new Vector2(x, -y);
        rect.sizeDelta = new Vector2(width, height);
        return rect;
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }

    private async void GenerateOffer()
    {
        int request = ++revision;
        busy = true;
        Refresh();
        try { await peer.CreateOffer(); }
        catch (OperationCanceledException) { }
        catch (Exception error) { if (request == revision && IsOpen) ShowError(FriendlyError(error)); }
        finally { if (request == revision && IsOpen) { busy = false; UpdateControls(); } }
    }

    public void OpenTurnServers()
    {
        if (!IsOpen || !host || closing || turnOverlay || peer.IsConnected) return;
        turnClosing = false;
        turnPreviousSelection = EventSystem.current ? EventSystem.current.currentSelectedGameObject : null;
        if (EventSystem.current) EventSystem.current.SetSelectedGameObject(null);
        paperOpacity.interactable = false;
        turnOverlay = Rect("TURN servers overlay", modal); Stretch(turnOverlay);
        var shade = turnOverlay.gameObject.AddComponent<Image>(); shade.color = new Color(.09f, .065f, .04f, .25f);
        turnOpacity = turnOverlay.gameObject.AddComponent<CanvasGroup>(); turnOpacity.alpha = 0;
        turnPaper = Rect("TURN servers paper", turnOverlay); turnPaper.sizeDelta = PaperSize;
        var image = turnPaper.gameObject.AddComponent<Image>(); image.sprite = paperSprite; image.preserveAspect = true;
        Text("TURN office", "HORSING AROUND  /  FIELD OFFICE", 160, 94, 460, 26, 16, true, Muted, codeFont, turnPaper);
        Text("TURN heading", "ICE servers", 90, 145, 600, 70, 47, true, null, null, turnPaper);
        Text("TURN instructions", "Paste your provider's ICE Servers JSON. Player 2 receives the connection addresses through the offer.",
            90, 232, 600, 80, 24, false, null, null, turnPaper);
        Text("TURN format", "Accepts an array or an object containing iceServers.", 90, 326, 600, 48, 21, false, Muted, null, turnPaper);
        turnField = Field("TURN servers JSON", 90, 392, 600, 538,
            "[{\n  \"urls\": [\"turn:turn.example.com:3478\"],\n  \"username\": \"...\",\n  \"credential\": \"...\"\n}]", false, turnPaper);
        turnField.characterLimit = HorsingAround.Networking.IceServerConfiguration.MaximumJsonCharacters;
        turnField.textComponent.fontSize = 18;
        ((TextMeshProUGUI)turnField.placeholder).fontSize = 20;
        turnField.SetTextWithoutNotify(peer.IceServersJson);
        turnField.onValueChanged.AddListener(_ => turnError.text = "");
        PaperButton("Paste JSON", 90, 948, 180, 48, PasteTurnServers, false, out _, 23, turnPaper);
        PaperButton("Apply ICE servers", 299, 948, 391, 48, () => ApplyTurnServers(false), true, out _, 23, turnPaper);
        turnError = Text("TURN validation", "", 90, 1010, 600, 56, 22, false, new Color32(145, 59, 36, 255), null, turnPaper);
        PaperButton("X", 660, 88, 40, 36, CloseTurnServers, false, out _, 22, turnPaper);
        turnProgress = 0;
        MenuButtonClickSound.PlayMotion(paperSwoosh, swooshVolume, .3f, swooshStartTime);
        turnAnimation = StartCoroutine(AnimateTurnServers(true));
        UpdateControls();
    }

    public void PasteTurnServers()
    {
        if (!turnField) return;
        string json = GUIUtility.systemCopyBuffer;
        if (json.Length > HorsingAround.Networking.IceServerConfiguration.MaximumJsonCharacters)
        { turnError.text = "That ICE servers list is too long."; return; }
        turnField.text = json; turnField.ActivateInputField(); turnField.caretPosition = 0;
    }

    public void ApplyTurnServers(bool useDefault = false)
    {
        if (!turnField || !host || closing || turnClosing) return;
        if (!useDefault && string.IsNullOrWhiteSpace(turnField.text)) { turnError.text = "Paste your provider's ICE servers JSON first."; return; }
        try
        {
            // Validate before invalidating the current offer or cancelling work.
            if (!useDefault) HorsingAround.Networking.IceServerConfiguration.Parse(turnField.text);
            revision++; busy = false;
            peer.ConfigureIceServers(useDefault ? "" : turnField.text);
            hostDraft = ""; remoteField.SetTextWithoutNotify("");
            copiedUntil = 0; copyLabel.text = "Copy signature";
            DismissTurnServers(); GenerateOffer();
        }
        catch (FormatException error) { turnError.text = error.Message; }
    }

    public void CloseTurnServers()
    {
        if (!turnOverlay || turnClosing) return;
        if (peer.HasCustomIceServers) ApplyTurnServers(true);
        else DismissTurnServers();
    }

    private void DismissTurnServers()
    {
        turnClosing = true;
        if (turnAnimation != null) StopCoroutine(turnAnimation);
        turnAnimation = StartCoroutine(AnimateTurnServers(false));
    }

    private IEnumerator AnimateTurnServers(bool show)
    {
        turnOpacity.interactable = false;
        float from = turnProgress, target = show ? 1 : 0;
        for (float elapsed = 0; elapsed < turnDialogDuration; elapsed += Time.unscaledDeltaTime)
        {
            turnProgress = Mathf.Lerp(from, target, Mathf.Clamp01(elapsed / turnDialogDuration));
            FitPaper(); yield return null;
        }
        turnProgress = target; FitPaper(); turnAnimation = null;
        if (show) { turnOpacity.interactable = true; turnField.ActivateInputField(); }
        else
        {
            if (EventSystem.current) EventSystem.current.SetSelectedGameObject(null);
            turnOverlay.gameObject.SetActive(false); Destroy(turnOverlay.gameObject);
            turnOverlay = turnPaper = null; turnField = null; turnError = null; turnOpacity = null;
            paperOpacity.interactable = !closing && flightProgress >= 1;
            if (EventSystem.current && turnPreviousSelection) EventSystem.current.SetSelectedGameObject(turnPreviousSelection);
            turnPreviousSelection = null; UpdateControls();
        }
    }

    public void CloseTopLayer() { if (turnOverlay) CloseTurnServers(); else Close(); }

    public async void SubmitSignature()
    {
        if (busy || peer.IsBusy || closing) return;
        if (host && string.IsNullOrEmpty(peer.LocalSignature)) { GenerateOffer(); return; }
        int request = ++revision;
        busy = true;
        UpdateControls();
        try
        {
            if (host) await peer.AcceptAnswer(remoteField.text);
            else await peer.AcceptOffer(remoteField.text);
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { if (request == revision && IsOpen) ShowError(FriendlyError(error)); }
        finally { if (request == revision && IsOpen) { busy = false; UpdateControls(); } }
    }

    public void CopySignature()
    {
        if (string.IsNullOrEmpty(peer.LocalSignature)) return;
        GUIUtility.systemCopyBuffer = peer.LocalSignature;
        copiedUntil = Time.unscaledTimeAsDouble + 1.8;
        copyLabel.text = "Copied";
    }

    public void PasteSignature()
    {
        if (!remoteField || !remoteField.interactable) return;
        remoteField.text = GUIUtility.systemCopyBuffer;
        remoteField.ActivateInputField();
        remoteField.caretPosition = remoteField.text.Length;
    }

    public void RestartAgreement()
    {
        if (busy || closing) return;
        revision++;
        peer.Disconnect();
        remoteField.text = "";
        if (host) GenerateOffer();
        else Refresh();
    }

    private void Refresh()
    {
        if (!IsOpen || !localField || closing) return;
        string signature = peer.LocalSignature ?? "";
        if (localField.text != signature) localField.SetTextWithoutNotify(signature);
        status.text = peer.Status;
        status.color = peer.IsConnected ? new Color32(63, 101, 65, 255) : Muted;
        stamp.gameObject.SetActive(peer.IsConnected);
        UpdateControls();
    }

    private void UpdateControls()
    {
        if (!IsOpen || !actionButton) return;
        bool working = busy || peer.IsBusy;
        bool hasSignature = !string.IsNullOrEmpty(peer.LocalSignature);
        if (turnButton) turnButton.interactable = !closing && !peer.IsConnected && !turnOverlay;
        copyButton.interactable = hasSignature && !working;
        remoteField.interactable = !working && !peer.IsConnected && (host || !hasSignature);
        pasteButton.interactable = remoteField.interactable;
        restartButton.interactable = !working;
        if (peer.IsConnected)
        {
            actionLabel.text = "Agreement sealed";
            actionButton.interactable = false;
        }
        else if (host && !hasSignature)
        {
            actionLabel.text = working ? "Signing..." : "Try signing again";
            actionButton.interactable = !working;
        }
        else
        {
            actionLabel.text = working ? "Signing..." : host ? "Seal agreement" : hasSignature ? "Awaiting seal..." : "Add my signature";
            actionButton.interactable = !working && (host || !hasSignature) && !string.IsNullOrWhiteSpace(remoteField.text);
        }
    }

    private void ShowError(string message)
    {
        status.text = message;
        status.color = new Color32(145, 59, 36, 255);
    }

    private static string FriendlyError(Exception error) => error is FormatException || error is TimeoutException
        ? error.Message : "Could not sign this agreement. Check your Wi-Fi connection and try a fresh signature.";

    private void LateUpdate()
    {
        if (!IsOpen || !paper || closing) return;
        FitPaper();
        if (copiedUntil > 0 && Time.unscaledTimeAsDouble >= copiedUntil)
        {
            copiedUntil = 0;
            copyLabel.text = "Copy signature";
        }
    }

    private void FitPaper()
    {
        if (!paper) return;
        Vector2 available = ((RectTransform)transform).rect.size;
        Vector2 center = Vector2.zero;
        float fit = Mathf.Max(.01f, Mathf.Min(available.x * .92f / PaperSize.x, available.y * .94f / PaperSize.y));
        float t = Mathf.Clamp01(flightProgress);
        float eased = 1 - Mathf.Pow(1 - t, 4);
        float settle = Mathf.Sin(t * Mathf.PI) * 9 * (1 - t);
        paper.localScale = Vector3.one * fit * Mathf.Lerp(.94f, 1, eased);
        paper.anchoredPosition = center + new Vector2(Mathf.Lerp(-85, 0, eased),
            Mathf.Lerp(available.y / 2 + PaperSize.y * fit / 2 + 60, 0, eased) - settle);
        paper.localRotation = Quaternion.Euler(0, 0, Mathf.Lerp(-16, -.65f, eased));
        paperOpacity.alpha = Mathf.SmoothStep(0, 1, t * 3);
        dim.color = new Color(.09f, .065f, .04f, .26f * Mathf.SmoothStep(0, 1, t * 2));
        softenedBackdrop.color = new Color(1, 1, 1, Mathf.SmoothStep(0, 1, t * 2));
        if (turnButton && requirementsText && !turnButtonFitted)
        {
            // Continue the existing instruction on its final line; preserve
            // both papers' original text, wrapping and signature positions.
            requirementsText.ForceMeshUpdate();
            var info = requirementsText.textInfo;
            if (info.characterCount > 0 && info.lineCount > 0)
            {
                var line = info.lineInfo[info.lineCount - 1];
                var last = info.characterInfo[line.lastVisibleCharacterIndex];
                var buttonRect = (RectTransform)turnButton.transform;
                buttonRect.anchoredPosition = requirementsText.rectTransform.anchoredPosition
                    + new Vector2(last.xAdvance + 10, (line.ascender + line.descender) * .5f + buttonRect.sizeDelta.y * .5f);
                turnButtonFitted = true;
            }
        }
        if (turnPaper)
        {
            float popup = Mathf.SmoothStep(0, 1, turnProgress);
            turnOpacity.alpha = popup;
            turnPaper.localScale = Vector3.one * fit * icePaperScale * Mathf.Lerp(.96f, 1, popup);
            turnPaper.anchoredPosition = new Vector2(0, 32 * (1 - popup));
            turnPaper.localRotation = Quaternion.Euler(0, 0, -.65f);
        }
    }

    public void Close()
    {
        if (!IsOpen || closing) return;
        closing = true;
        revision++;
        if (peer.IsBusy) peer.Disconnect();
        if (remoteField)
        {
            if (host) hostDraft = remoteField.text;
            else guestDraft = remoteField.text;
        }
        StopAllCoroutines();
        StartCoroutine(Leave());
    }

    private IEnumerator Leave()
    {
        if (paper)
        {
            MenuButtonClickSound.PlayMotion(paperSwoosh, swooshVolume, .35f, swooshStartTime);
            paperOpacity.interactable = false;
            for (float t = 0; t < .25f; t += Mathf.Min(Time.unscaledDeltaTime, 1f / 30))
            {
                float fade = 1 - Mathf.SmoothStep(0, 1, t / .25f);
                paperOpacity.alpha = fade;
                paper.anchoredPosition += Vector2.up * 180 * Time.unscaledDeltaTime;
                paper.Rotate(0, 0, 24 * Time.unscaledDeltaTime);
                backdrop.color = new Color(1, 1, 1, fade);
                softenedBackdrop.color = new Color(1, 1, 1, fade);
                dim.color = new Color(.09f, .065f, .04f, .26f * fade);
                yield return null;
            }
        }
        ReleaseView();
        IsOpen = closing = busy = false;
        menu.SetMenuInputEnabled(true);
        if (EventSystem.current && previouslySelected) EventSystem.current.SetSelectedGameObject(previouslySelected);
    }

    private void ReleaseView()
    {
        if (EventSystem.current && modal && EventSystem.current.currentSelectedGameObject &&
            EventSystem.current.currentSelectedGameObject.transform.IsChildOf(modal)) EventSystem.current.SetSelectedGameObject(null);
        if (modal) { modal.gameObject.SetActive(false); Destroy(modal.gameObject); }
        if (capturedFrame) { capturedFrame.Release(); Destroy(capturedFrame); }
        if (softenedFrame) { softenedFrame.Release(); Destroy(softenedFrame); }
        if (blurMaterial) Destroy(blurMaterial);
        modal = paper = null;
        capturedFrame = null;
        softenedFrame = null;
        blurMaterial = null;
        localField = remoteField = null;
        turnOverlay = turnPaper = null; turnField = null; turnError = null; turnOpacity = null;
        turnAnimation = null; turnButton = null; turnPreviousSelection = null;
        requirementsText = null;
        turnButtonFitted = false;
    }

    private void OnDisable()
    {
        revision++;
        StopAllCoroutines();
        if (peer) { peer.Changed -= Refresh; if (peer.IsBusy) peer.Disconnect(); }
        ReleaseView();
        if (menu) menu.SetMenuInputEnabled(true);
        IsOpen = closing = false;
        ReleaseFonts();
    }

    private void ReleaseFonts()
    {
        foreach (var font in new[] { bodyFont, codeFont })
        {
            if (!font) continue;
            foreach (var texture in font.atlasTextures) if (texture) Destroy(texture);
            if (font.material) Destroy(font.material);
            Destroy(font);
        }
        bodyFont = codeFont = null;
    }

    private void OnDestroy() => ReleaseFonts();
}
