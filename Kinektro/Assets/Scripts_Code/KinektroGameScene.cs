using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.XR.Interaction.Toolkit.UI;

[DefaultExecutionOrder(-500)]
public class KinektroGameScene : MonoBehaviour
{
    [SerializeField] private DJPipelineEvaluator evaluator;
    [SerializeField] private CrossPC_OculusBridge vrBridge;
    [SerializeField] private CrossPC_KinectBridge pcBridge;
    [SerializeField] private GameObject poseMapper;
    [SerializeField] private GameObject xrRig;
    [SerializeField] private GameObject consoleTutorial;
    [SerializeField] private GameObject consoleTutorialCanvas;

    private bool waitingToStart;

    private void Awake()
    {
        if (KinektroSession.Role == KinektroRole.Unselected) return;

        bool isPc = KinektroSession.Role == KinektroRole.GamePc || KinektroSession.Role == KinektroRole.TutorialPc;
        bool isCoopVr = KinektroSession.Role == KinektroRole.GameVr;
        consoleTutorial.SetActive(false);
        consoleTutorialCanvas.SetActive(false);

        if (isPc)
        {
            vrBridge.gameObject.SetActive(false);
            evaluator.gameObject.SetActive(false);
            if (xrRig != null) xrRig.SetActive(false);
            poseMapper.SetActive(true);
            pcBridge.gameObject.SetActive(true);
        }
        else
        {
            poseMapper.SetActive(false);
            pcBridge.gameObject.SetActive(false);
            vrBridge.gameObject.SetActive(isCoopVr);
            if (!isCoopVr) evaluator.bridge = null;
            if (isCoopVr) ConfigureVrInput();
            waitingToStart = isCoopVr;
        }
    }

    private static void ConfigureVrInput()
    {
        var eventSystem = FindObjectOfType<EventSystem>();
        if (eventSystem == null || !eventSystem.TryGetComponent(out XRUIInputModule input)) return;

        foreach (BaseInputModule module in eventSystem.GetComponents<BaseInputModule>())
        {
            if (module != input) module.enabled = false;
        }
        input.enableMouseInput = false;
        input.enableTouchInput = false;
        input.enableGamepadInput = false;
        input.enableJoystickInput = false;
        eventSystem.sendNavigationEvents = false;
    }

    private void Update()
    {
        if (!waitingToStart || !vrBridge.PeerReady || evaluator.HeadsetSuspended) return;
        waitingToStart = false;
        evaluator.StartCountdown();
    }
}
