using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit.Locomotion;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Gravity;

[RequireComponent(typeof(XROrigin))]
[DefaultExecutionOrder(-100)]
public class XRHeadsetRecovery : MonoBehaviour
{
    [SerializeField] private DJPipelineEvaluator evaluator;
    [Tooltip("Punto fijo del mundo a la altura del piso de la cabina. Si se deja vacío, se usa la posición inicial del rig.")]
    [SerializeField] private Transform safeFloorOrigin;
    [SerializeField] private bool fixedStationInPractice = true;
    [SerializeField] private bool logTrackingChanges;

    private const float StableTrackingSeconds = 0.3f;
    private const float BelowFloorTolerance = 0.15f;
    private const float MinimumHeadHeight = 0.2f;

    private XROrigin xrOrigin;
    private Transform origin;
    private CharacterController body;
    private LocomotionProvider[] providers;
    private bool[] enabledBeforeLock;
    private Pose lastSafePose;
    private float floorY;
    private float stableSince = -1f;
    private bool initialized;
    private bool hasSeenXR;
    private bool applicationPaused;
    private bool suspended;
    private bool locomotionLocked;
    private bool fixedStation;

    private void Start()
    {
        xrOrigin = GetComponent<XROrigin>();
        origin = xrOrigin.Origin != null ? xrOrigin.Origin.transform : transform;
        body = origin.GetComponent<CharacterController>();
        providers = GetComponentsInChildren<LocomotionProvider>(true);
        enabledBeforeLock = new bool[providers.Length];

        Transform initial = safeFloorOrigin != null ? safeFloorOrigin : origin;
        lastSafePose = new Pose(initial.position, initial.rotation);
        floorY = initial.position.y;
        fixedStation = fixedStationInPractice && evaluator != null && evaluator.InPractice;
        initialized = true;
        if (fixedStation) SetLocomotionLocked(true);
    }

    private void Update()
    {
        hasSeenXR |= XRSettings.isDeviceActive;
        if (!hasSeenXR) return;

        InputDevice head = InputDevices.GetDeviceAtXRNode(XRNode.Head);
        if (applicationPaused || !HasHeadTracking(head) || xrOrigin.CameraInOriginSpaceHeight < MinimumHeadHeight)
        {
            stableSince = -1f;
            SetSuspended(true);
            return;
        }

        if (suspended)
        {
            if (stableSince < 0f) stableSince = Time.unscaledTime;
            if (Time.unscaledTime - stableSince < StableTrackingSeconds) return;

            if (IsBelowFloor()) RestoreSafePose();
            SetSuspended(false);
        }

        if (!IsBelowFloor()) lastSafePose = new Pose(origin.position, origin.rotation);
    }

    private static bool HasHeadTracking(InputDevice head)
    {
        if (!head.isValid) return false;
        if (head.TryGetFeatureValue(CommonUsages.userPresence, out bool present) && !present)
            return false;
        if (head.TryGetFeatureValue(CommonUsages.isTracked, out bool tracked) && !tracked)
            return false;

        return !head.TryGetFeatureValue(CommonUsages.trackingState, out InputTrackingState tracking) ||
            (tracking & InputTrackingState.Position) != 0;
    }

    private bool IsBelowFloor() => origin.position.y < floorY - BelowFloorTolerance;

    private void RestoreSafePose()
    {
        bool hadBody = body != null && body.enabled;
        if (hadBody) body.enabled = false;
        origin.SetPositionAndRotation(lastSafePose.position, lastSafePose.rotation);
        Physics.SyncTransforms();
        if (hadBody) body.enabled = true;
        if (logTrackingChanges) Debug.Log("[XR] Origen restaurado al último punto seguro.", this);
    }

    private void SetSuspended(bool pause)
    {
        if (suspended == pause) return;
        suspended = pause;
        SetLocomotionLocked(pause || fixedStation);
        if (evaluator != null) evaluator.SetHeadsetSuspended(pause);
        if (logTrackingChanges)
            Debug.Log($"[XR] Tracking pausado: {pause}, origen Y: {origin.position.y:F2}, visor local Y: {xrOrigin.CameraInOriginSpaceHeight:F2}.", this);
    }

    private void SetLocomotionLocked(bool locked)
    {
        if (locked == locomotionLocked) return;
        locomotionLocked = locked;
        for (int i = 0; i < providers.Length; i++)
        {
            LocomotionProvider provider = providers[i];
            if (provider == null) continue;
            if (provider is GravityProvider gravity) gravity.ResetFallForce();
            if (locked) enabledBeforeLock[i] = provider.enabled;
            provider.enabled = !locked && enabledBeforeLock[i];
        }
    }

    private void OnApplicationPause(bool pause)
    {
        applicationPaused = pause;
        if (pause && initialized && hasSeenXR)
        {
            stableSince = -1f;
            SetSuspended(true);
        }
    }

    private void OnDisable()
    {
        if (!initialized) return;
        SetLocomotionLocked(false);
        if (evaluator != null) evaluator.SetHeadsetSuspended(false);
        suspended = false;
        stableSince = -1f;
    }

    private void OnEnable()
    {
        if (initialized && fixedStation) SetLocomotionLocked(true);
    }
}
