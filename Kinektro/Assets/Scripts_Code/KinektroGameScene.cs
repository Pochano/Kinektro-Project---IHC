using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.UI;

[DefaultExecutionOrder(-500)]
public class KinektroGameScene : MonoBehaviour
{
    [SerializeField] private DJPipelineEvaluator evaluator;
    [SerializeField] private CrossPC_OculusBridge vrBridge;
    [SerializeField] private CrossPC_KinectBridge pcBridge;
    [SerializeField] private TutorialCalibracionJugadorB pcTutorial;
    [SerializeField] private GameObject poseMapper;
    [SerializeField] private GameObject xrRig;
    [SerializeField] private GameObject consoleTutorial;
    [SerializeField] private GameObject consoleTutorialCanvas;
    [SerializeField] private DJPipelineChart cooperativeChart;
    [SerializeField] private LightPipelineController lightController;
    [SerializeField] private LightPipelineChart cooperativeLightChart;

    private Action<string> send;
    private bool isVrHost;
    private long resultRound;
    private bool localVote;
    private bool remoteVote;
    private bool awaitingRematchAck;
    private bool leaving;

    internal long ReadinessRound { get; private set; }
    internal bool CanVote => resultRound != 0 && !localVote;
    internal string RematchStatus => localVote
        ? "Esperando que tu compañero acepte la revancha…"
        : remoteVote
            ? (isVrHost ? "El jugador Kinect quiere una revancha." : "El jugador de VR quiere una revancha.")
            : "";

    private void Awake()
    {
        bool isPc = KinektroSession.Role == KinektroRole.GamePc || KinektroSession.Role == KinektroRole.TutorialPc;
        bool isCoopVr = KinektroSession.Role == KinektroRole.GameVr;
        isVrHost = isCoopVr;
        if (consoleTutorial != null) consoleTutorial.SetActive(false);
        if (consoleTutorialCanvas != null) consoleTutorialCanvas.SetActive(false);

        if (isPc)
        {
            vrBridge.gameObject.SetActive(false);
            evaluator.gameObject.SetActive(false);
            if (xrRig != null) xrRig.SetActive(false);
            CreateDesktopCamera();
            poseMapper.SetActive(true);
            pcBridge.gameObject.SetActive(true);
            pcBridge.RoundFlow = this;
            if (KinektroSession.Role == KinektroRole.GamePc) send = pcBridge.SendRoundMessage;
            CalibracionJugador.Limpiar();
            if (pcTutorial != null) pcTutorial.gameObject.SetActive(true);
            ConfigureInput(false);
        }
        else
        {
            poseMapper.SetActive(false);
            if (pcTutorial != null) pcTutorial.gameObject.SetActive(false);
            pcBridge.gameObject.SetActive(false);
            vrBridge.gameObject.SetActive(isCoopVr);
            if (!isCoopVr) evaluator.bridge = null;
            evaluator.RoundFlow = this;
            if (isCoopVr)
            {
                vrBridge.RoundFlow = this;
                send = vrBridge.SendRoundMessage;
                if (cooperativeChart != null) evaluator.activeChart = cooperativeChart;
                if (lightController != null && cooperativeLightChart != null) lightController.ActivarChart(cooperativeLightChart);
                ConfigureInput(true);
            }
        }
    }

    private void CreateDesktopCamera()
    {
        // The desktop canvases draw over a dedicated background on Display 1.
        var camera = new GameObject("Cámara PC", typeof(Camera)).GetComponent<Camera>();
        camera.transform.SetParent(transform, false);
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0.05f, 0.05f, 0.09f);
        camera.cullingMask = 0;
        camera.stereoTargetEye = StereoTargetEyeMask.None;
    }

    private static void ConfigureInput(bool vr)
    {
        var eventSystem = FindObjectOfType<EventSystem>();
        if (eventSystem == null) return;
        if (!eventSystem.TryGetComponent(out XRUIInputModule input))
            input = eventSystem.gameObject.AddComponent<XRUIInputModule>();

        BaseInputModule activeModule = input;
        if (!vr && eventSystem.TryGetComponent(out InputSystemUIInputModule desktopInput))
            activeModule = desktopInput;
        foreach (BaseInputModule module in eventSystem.GetComponents<BaseInputModule>())
        {
            module.enabled = module == activeModule;
        }
        input.enableXRInput = vr;
        input.enableMouseInput = !vr;
        input.enableTouchInput = false;
        input.enableGamepadInput = false;
        input.enableJoystickInput = false;
        eventSystem.sendNavigationEvents = !vr;
    }

    private void Start()
    {
        if (KinektroSession.Role == KinektroRole.GameVr)
            evaluator.StartCooperativeCountdown();
    }

    internal void ShowRoundResult(long round)
    {
        if (send != null) resultRound = round;
    }

    internal void VoteRematch()
    {
        if (!CanVote) return;
        localVote = true;
        RepeatRoundMessages();
        TryBeginRematch();
        RefreshResult();
    }

    internal void RepeatRoundMessages()
    {
        if (awaitingRematchAck) send?.Invoke($"REMATCH_BEGIN|{ReadinessRound}");
        else if (localVote && resultRound != 0) send?.Invoke($"REMATCH_VOTE|{resultRound}");
    }

    internal void HandleRoundMessage(string[] parts)
    {
        if (send == null || leaving) return;
        if (parts[0] == "SESSION_LEAVE")
        {
            LoadMenu();
            return;
        }

        if (parts.Length != 2 || !long.TryParse(parts[1], out long round) || round == 0) return;
        switch (parts[0])
        {
            case "REMATCH_VOTE" when round == resultRound:
                if (remoteVote) return;
                remoteVote = true;
                TryBeginRematch();
                RefreshResult();
                break;
            case "REMATCH_BEGIN" when !isVrHost:
                if (round == resultRound && localVote)
                {
                    ResetVotes(round);
                    pcBridge.RecalibrateForRematch();
                    if (pcTutorial != null) pcTutorial.OpenCalibrationForRematch();
                }
                if (round == ReadinessRound) send.Invoke($"REMATCH_ACK|{round}");
                break;
            case "REMATCH_ACK" when isVrHost && round == ReadinessRound:
                awaitingRematchAck = false;
                break;
        }
    }

    private void TryBeginRematch()
    {
        if (!isVrHost || !localVote || !remoteVote) return;
        ResetVotes(resultRound);
        awaitingRematchAck = true;
        vrBridge.ResetPlayerReadiness();
        RepeatRoundMessages();
        evaluator.StartCooperativeCountdown();
    }

    private void ResetVotes(long completedRound)
    {
        ReadinessRound = completedRound;
        resultRound = 0;
        localVote = remoteVote = false;
    }

    private void RefreshResult()
    {
        if (isVrHost) evaluator.ActualizarScoreComboUI();
        else pcBridge.RefreshRoundActions();
    }

    internal void LeaveRound()
    {
        if (leaving) return;
        for (int i = 0; i < 3; i++) send?.Invoke("SESSION_LEAVE");
        LoadMenu();
    }

    private void LoadMenu()
    {
        if (leaving) return;
        leaving = true;
        if (isVrHost) evaluator.AbortarPipeline();
        KinektroSession.Select(KinektroRole.Unselected);
        SceneManager.LoadScene("Escena_1");
    }

    internal static RectTransform CreateRoundRect(string name, Transform parent, Vector2 position, Vector2 size)
    {
        var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
        return rect;
    }

    internal static Button CreateRoundButton(Transform parent, string label, Vector2 position, Vector2 size, bool xr, Action click)
    {
        var rect = CreateRoundRect(label, parent, position, size);
        var background = rect.gameObject.AddComponent<Image>();
        background.color = new Color(0.19f, 0.31f, 0.55f);
        var button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = background;
        var text = CreateRoundRect("Texto", rect, Vector2.zero, size).gameObject.AddComponent<Text>();
        text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        text.fontSize = 26;
        text.color = Color.white;
        text.alignment = TextAnchor.MiddleCenter;
        text.raycastTarget = false;
        text.text = label;
        button.onClick.AddListener(() => click());
        if (xr) CanvasXRButton.Attach(button);
        return button;
    }
}
