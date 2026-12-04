using System;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit.UI;

public class MainMenuManager : MonoBehaviour
{
    public GameObject mainMenuCanvas;
    public Button playButton;
    public Button tutorialButton;
    private enum DeviceMode { Automatico, VR, PC }
    [SerializeField] private DeviceMode deviceMode;

    private enum Page { Home, Tutorial, Waiting, Join }
    private Page page;
    private Canvas menuCanvas;
    private Canvas desktopCanvas;
    private GameObject homePanel;
    private EventSystem eventSystem;
    private XRUIInputModule xrInput;
    private bool usingVrControllers;
    private RectTransform panel;
    private Text status;
    private Font font;
    private CancellationTokenSource matchCancellation;
    private Task<IPAddress> match;
    private KinektroRole matchRole;

    private void Start()
    {
        if (mainMenuCanvas == null || !mainMenuCanvas.TryGetComponent(out menuCanvas))
        {
            Debug.LogError("[Menú] Asigna el Canvas 3D de Menu en Escena_1.", this);
            enabled = false;
            return;
        }

        mainMenuCanvas.SetActive(true);
        menuCanvas.renderMode = RenderMode.WorldSpace;
        if (menuCanvas.worldCamera == null) menuCanvas.worldCamera = Camera.main;
        // XR selects the button collider. Desktop input uses the GraphicRaycaster below.
        if (menuCanvas.TryGetComponent(out TrackedDeviceGraphicRaycaster raycaster))
            raycaster.enabled = false;
        foreach (var button in mainMenuCanvas.GetComponentsInChildren<Button>(true))
            CanvasXRButton.Attach(button);

        font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        eventSystem = FindObjectOfType<EventSystem>();
        if (eventSystem == null)
            eventSystem = new GameObject("EventSystem", typeof(EventSystem)).GetComponent<EventSystem>();
        if (!eventSystem.TryGetComponent(out xrInput))
            xrInput = eventSystem.gameObject.AddComponent<XRUIInputModule>();

        if (mainMenuCanvas.GetComponent<GraphicRaycaster>() == null)
            mainMenuCanvas.AddComponent<GraphicRaycaster>();

        if (playButton != null && tutorialButton != null && playButton.transform.parent == tutorialButton.transform.parent &&
            playButton.transform.parent != menuCanvas.transform)
            homePanel = playButton.transform.parent.gameObject;

        SetMenuMode(deviceMode == DeviceMode.VR || (deviceMode == DeviceMode.Automatico && HeadsetAvailable()));
        ShowHome();
    }

    public void OnPlayPressed()
    {
        if (page != Page.Home) return;
        if (usingVrControllers) ShowWaiting();
        else ShowJoin();
    }

    public void OnTutorialPressed()
    {
        if (page != Page.Home) return;
        OpenPanel(Page.Tutorial, "Tutorial");
        if (usingVrControllers)
            AddButton("VR · Consola", 23, () => Load(KinektroRole.TutorialVr, "Escena_2"));
        else
            AddButton("PC · Poses", 23, () => Load(KinektroRole.TutorialPc, "Escena_3"));
        AddButton("Volver", -104, ShowHome);
    }

    private void ShowHome()
    {
        CancelMatch();
        page = Page.Home;
        ClosePanel();

        ToggleOriginalButtons(usingVrControllers);
        if (!usingVrControllers)
        {
            OpenPanel(Page.Home, "Kinektro · Jugador Kinect");
            AddButton("Jugar", 25, OnPlayPressed);
            AddButton("Tutorial", -50, OnTutorialPressed);
        }
    }

    private void ShowWaiting()
    {
        CancelMatch();
        OpenPanel(Page.Waiting, "Esperando una solicitud del jugador 2");
        IPAddress hostAddress = KinektroLanLobby.LocalLanIpv4Address();
        status = AddText(hostAddress != null
            ? $"IPv4 que debe ingresar el jugador 2\n{hostAddress}"
            : "Conecta esta PC a la red local para mostrar su IPv4.", 53, 26);
        AddButton("Jugar solo", -35, () => Load(KinektroRole.Unselected, "Escena_3"));
        AddButton("Volver", -105, ShowHome);
        matchCancellation = new CancellationTokenSource();
        matchRole = KinektroRole.GameVr;
        match = KinektroLanLobby.WaitForPlayer(matchCancellation.Token);
    }

    private void ShowJoin()
    {
        CancelMatch();
        OpenPanel(Page.Join, "Unirse a la PC del visor");
        status = AddText("Escribe la IPv4 que aparece en la PC del jugador VR.", 74, 26);
        InputField address = AddIpField(18);
        AddButton("Enviar solicitud", -53, () => Join(address.text));
        AddButton("Volver", -126, ShowHome);
    }

    private void Join(string address)
    {
        if (match != null) return;
        if (!IPAddress.TryParse(address.Trim(), out IPAddress host) ||
            host.AddressFamily != AddressFamily.InterNetwork || IPAddress.Any.Equals(host))
        {
            status.text = "Escribe una IPv4 válida de la PC VR.";
            return;
        }

        status.text = "Enviando solicitud a " + host + "…";
        matchCancellation = new CancellationTokenSource();
        matchRole = KinektroRole.GamePc;
        match = KinektroLanLobby.JoinPlayer(host, matchCancellation.Token);
    }

    private void Update()
    {
        if (page == Page.Home && deviceMode == DeviceMode.Automatico && !usingVrControllers && HeadsetAvailable())
        {
            SetMenuMode(true);
            ShowHome();
        }
        if (match == null || !match.IsCompleted) return;
        Task<IPAddress> completed = match;
        match = null;
        matchCancellation.Dispose();
        matchCancellation = null;

        if (completed.Status == TaskStatus.RanToCompletion)
        {
            Load(matchRole, "Escena_3", completed.Result);
            return;
        }

        if (completed.Exception != null) Debug.LogWarning(completed.Exception.GetBaseException().Message);
        status.text = page == Page.Join
            ? "La PC VR no respondió. Revisa la dirección y vuelve a intentar."
            : "No se pudo abrir la sala. Vuelve al menú e intenta de nuevo.";
    }

    private static bool HeadsetAvailable() =>
        XRSettings.isDeviceActive || InputDevices.GetDeviceAtXRNode(XRNode.Head).isValid;

    private void SetMenuMode(bool vr)
    {
        usingVrControllers = vr;
        if (vr) SonidosPartida.IniciarBateria();
        else SonidosPartida.DetenerBateria();
        menuCanvas.enabled = vr;
        if (!vr && desktopCanvas == null)
        {
            var desktop = new GameObject("Menú Kinect 2D", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            desktop.transform.SetParent(transform.parent, false);
            desktopCanvas = desktop.GetComponent<Canvas>();
            desktopCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = desktop.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280, 720);
            scaler.matchWidthOrHeight = 0.5f;
            var backdrop = new GameObject("Fondo", typeof(Image)).GetComponent<Image>();
            var rect = backdrop.rectTransform;
            rect.SetParent(desktop.transform, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            backdrop.color = new Color(0.025f, 0.035f, 0.065f);
            backdrop.raycastTarget = false;
        }
        if (desktopCanvas != null) desktopCanvas.gameObject.SetActive(!vr);
        foreach (BaseInputModule module in eventSystem.GetComponents<BaseInputModule>())
            if (module != xrInput) module.enabled = false;
        xrInput.enableXRInput = vr;
        xrInput.enableMouseInput = !vr;
        xrInput.enableTouchInput = false;
        xrInput.enableGamepadInput = false;
        xrInput.enableJoystickInput = false;
        eventSystem.sendNavigationEvents = !vr;
    }

    private void Load(KinektroRole role, string scene, IPAddress peer = null)
    {
        CancelMatch();
        SonidosPartida.DetenerBateria();
        KinektroSession.Select(role, peer);
        SceneManager.LoadScene(scene);
    }

    private void CancelMatch()
    {
        if (matchCancellation == null) return;
        matchCancellation.Cancel();
        matchCancellation.Dispose();
        matchCancellation = null;
        if (match != null)
            _ = match.ContinueWith(failed => { _ = failed.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
        match = null;
    }

    private void ToggleOriginalButtons(bool active)
    {
        if (homePanel != null)
        {
            homePanel.SetActive(active);
            return;
        }
        if (playButton != null) playButton.gameObject.SetActive(active);
        if (tutorialButton != null) tutorialButton.gameObject.SetActive(active);
    }

    private void OpenPanel(Page nextPage, string title)
    {
        page = nextPage;
        ClosePanel();
        ToggleOriginalButtons(false);
        panel = Rect("Opciones", (usingVrControllers ? menuCanvas : desktopCanvas).transform, 0, 850, 400);
        if (usingVrControllers) panel.localPosition += new Vector3(0f, 0f, -20f);
        var background = panel.gameObject.AddComponent<Image>();
        background.color = new Color(0.04f, 0.055f, 0.11f, 0.98f);
        background.raycastTarget = false;
        AddText(title, 142, 36);
    }

    private void ClosePanel()
    {
        if (panel == null) return;
        panel.gameObject.SetActive(false);
        Destroy(panel.gameObject);
        panel = null;
    }

    private void AddButton(string label, float y, Action click)
    {
        var rect = Rect(label, panel, y, 540, 55);
        var image = rect.gameObject.AddComponent<Image>();
        image.color = new Color(0.19f, 0.31f, 0.55f);
        var button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        button.onClick.AddListener(() => click());
        CreateText(label, Rect("Texto", rect, 0, 520, 55), 27);
        if (usingVrControllers) CanvasXRButton.Attach(button);
    }

    private InputField AddIpField(float y)
    {
        var rect = Rect("Dirección IPv4", panel, y, 400, 48);
        var image = rect.gameObject.AddComponent<Image>();
        image.color = new Color(0.19f, 0.23f, 0.34f);
        var field = rect.gameObject.AddComponent<InputField>();
        field.targetGraphic = image;
        field.textComponent = CreateText("", Rect("Texto", rect, 0, 375, 48), 27);
        field.placeholder = CreateText("192.168.1.20", Rect("Ejemplo", rect, 0, 375, 48), 27);
        field.placeholder.color = new Color(0.7f, 0.74f, 0.82f);
        field.characterLimit = 15;
        return field;
    }

    private Text AddText(string content, float y, int size) =>
        CreateText(content, Rect("Texto", panel, y, 800, 62), size);

    private Text CreateText(string content, RectTransform rect, int size)
    {
        var text = rect.gameObject.AddComponent<Text>();
        text.font = font;
        text.fontSize = size;
        text.color = Color.white;
        text.alignment = TextAnchor.MiddleCenter;
        text.raycastTarget = false;
        text.text = content;
        return text;
    }

    private static RectTransform Rect(string name, Transform parent, float y, float width, float height)
    {
        var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
        rect.SetParent(parent, false);
        rect.gameObject.layer = parent.gameObject.layer;
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = new Vector2(0f, y);
        rect.sizeDelta = new Vector2(width, height);
        return rect;
    }

    private void OnDestroy()
    {
        CancelMatch();
        if (desktopCanvas != null) Destroy(desktopCanvas.gameObject);
    }
}
