using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

[DisallowMultipleComponent]
[RequireComponent(typeof(Button), typeof(BoxCollider), typeof(XRSimpleInteractable))]
public sealed class CanvasXRButton : MonoBehaviour
{
    private const float ColliderDepthMeters = 0.025f;

    private Button button;
    private BoxCollider box;
    private XRSimpleInteractable interactable;
    private int lastClickFrame = -1;

    public static void Attach(Button button)
    {
        if (button != null && !button.TryGetComponent<CanvasXRButton>(out _))
            button.gameObject.AddComponent<CanvasXRButton>();
    }

    private void Awake()
    {
        button = GetComponent<Button>();
        box = GetComponent<BoxCollider>();
        interactable = GetComponent<XRSimpleInteractable>();

        box.isTrigger = false;
        FitCollider();
        if (!interactable.colliders.Contains(box))
        {
            // Re-register so the interaction manager picks up the collider.
            bool wasEnabled = interactable.enabled;
            interactable.enabled = false;
            interactable.colliders.Add(box);
            interactable.enabled = wasEnabled;
        }
    }

    private void OnEnable()
    {
        interactable.firstHoverEntered.AddListener(OnHoverEntered);
        interactable.lastHoverExited.AddListener(OnHoverExited);
        interactable.selectExited.AddListener(OnReleased);
    }

    private void OnDisable()
    {
        interactable.firstHoverEntered.RemoveListener(OnHoverEntered);
        interactable.lastHoverExited.RemoveListener(OnHoverExited);
        interactable.selectExited.RemoveListener(OnReleased);
    }

    private void OnRectTransformDimensionsChange()
    {
        if (box != null) FitCollider();
    }

    private void LateUpdate()
    {
        if (interactable.isSelected) return;

        foreach (var interactor in interactable.interactorsHovering)
        {
            var trigger = interactor switch
            {
                NearFarInteractor nearFar => nearFar.uiPressInput,
                XRRayInteractor ray => ray.uiPressInput,
                _ => null
            };
            if (trigger == null || !trigger.ReadWasPerformedThisFrame()) continue;

            Click();
            return;
        }
    }

    private void FitCollider()
    {
        Rect rect = ((RectTransform)transform).rect;
        float depth = ColliderDepthMeters / Mathf.Max(Mathf.Abs(transform.lossyScale.z), 0.0001f);
        box.size = new Vector3(rect.width, rect.height, depth);
        box.center = rect.center;
    }

    private void OnHoverEntered(HoverEnterEventArgs args) => button.OnPointerEnter(null);
    private void OnHoverExited(HoverExitEventArgs args) => button.OnPointerExit(null);

    private void OnReleased(SelectExitEventArgs args)
    {
        if (!args.isCanceled) Click();
    }

    private void Click()
    {
        if (lastClickFrame == Time.frameCount || !button.isActiveAndEnabled || !button.IsInteractable()) return;

        lastClickFrame = Time.frameCount;
        button.onClick.Invoke();
    }
}
