using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.UI;

[RequireComponent(typeof(DJPipelineEvaluator))]
public class DJPracticeTutorial : MonoBehaviour
{
    [SerializeField] private DJPipelineChart practiceChart;

    [Header("Canvas del tutorial")]
    [SerializeField] private Canvas tutorialCanvas;
    [SerializeField] private TextMeshProUGUI instructionText;
    [SerializeField] private Button okButton;

    [Header("Controles de la consola")]
    [SerializeField] private VR_Knob_Joystick referenceKnob;
    [SerializeField] private VR_Fader referenceFader;
    [SerializeField] private VR_Boton transportButton;
    [SerializeField] private VR_Boton startButton;

    private enum Step { Welcome, Knob, Fader, Transport, StartButton, Notes, Precision, Timing, Chain, Complete }
    private Step step;
    private DJPipelineEvaluator evaluator;
    private float faderStartValue;
    private float nextConfirmationTime;
    private bool waitingForRound;
    private string message;
    private static DJPracticeTutorial activeTutorial;

    internal static bool IsActive => activeTutorial != null;

    private void Awake()
    {
        evaluator = GetComponent<DJPipelineEvaluator>();
        if (practiceChart == null || practiceChart.nodes.Count < 3 || tutorialCanvas == null ||
            instructionText == null || okButton == null || referenceKnob == null || referenceFader == null ||
            transportButton == null || startButton == null)
        {
            Debug.LogError("[Tutorial] Asigna el chart, el canvas original y los controles en el Inspector.", this);
            enabled = false;
            return;
        }

        activeTutorial = this;
        evaluator.ConfigurePractice(practiceChart);
        evaluator.OnPipelineStarted += OnRoundStarted;
        evaluator.OnNodeHitEvent += OnHit;
        evaluator.OnPracticeFinished += OnFinished;

        okButton.onClick.AddListener(Confirm);
        CanvasXRButton.Attach(okButton);
    }

    private void Start()
    {
        tutorialCanvas.gameObject.SetActive(true);
        if (tutorialCanvas.worldCamera == null) tutorialCanvas.worldCamera = Camera.main;
        if (tutorialCanvas.TryGetComponent(out TrackedDeviceGraphicRaycaster raycaster))
            raycaster.enabled = false;
        var label = okButton.GetComponentInChildren<TMP_Text>(true);
        if (label != null) label.text = "OK";
        instructionText.raycastTarget = false;
        SetStep(Step.Welcome);
    }

    private void Update()
    {
        if (evaluator.HeadsetSuspended)
        {
            Show("Pausa. Colócate el visor para continuar.", false);
            return;
        }

        if (step == Step.Fader && Mathf.Abs(referenceFader.currentValue - faderStartValue) >= 0.10f)
            SetStep(Step.Transport);

        if (evaluator.IsCountingDown)
        {
            Show($"{evaluator.CountdownNumber}\n{message}", false);
            return;
        }

        if (waitingForRound && !evaluator.IsRunning)
        {
            waitingForRound = false;
            SetStep(Step.StartButton);
            message = "No se pudo iniciar la pista. Pulsa nuevamente el botón amarillo.";
        }

        Show(message, CanConfirm());
    }

    private bool CanConfirm() =>
        step == Step.Welcome || step == Step.Knob || step == Step.Transport ||
        step == Step.Timing || step == Step.Complete;

    private void Confirm()
    {
        if (!CanConfirm() || evaluator.HeadsetSuspended || Time.unscaledTime < nextConfirmationTime) return;
        nextConfirmationTime = Time.unscaledTime + 0.2f;

        switch (step)
        {
            case Step.Welcome: SetStep(Step.Knob); break;
            case Step.Knob: SetStep(Step.Fader); break;
            case Step.Transport: SetStep(Step.StartButton); break;
            case Step.Timing:
                SetStep(Step.Chain);
                evaluator.PausePracticeForConfirmation(false);
                break;
            case Step.Complete:
                KinektroSession.Select(KinektroRole.Unselected);
                SceneManager.LoadScene("Escena_1");
                break;
        }
    }

    internal static bool HandlePhysicalStart(VR_Boton button)
    {
        if (activeTutorial == null || button != activeTutorial.startButton) return false;

        var tutorial = activeTutorial;
        if (tutorial.step == Step.StartButton && !tutorial.evaluator.HeadsetSuspended)
        {
            tutorial.SetStep(Step.Notes);
            tutorial.waitingForRound = true;
            tutorial.evaluator.StartPracticeFromController();
        }
        return true;
    }

    private void OnRoundStarted()
    {
        waitingForRound = false;
        SetStep(Step.Notes);
    }

    private void OnHit(PipelineNode note, int level)
    {
        if (step == Step.Notes)
            SetStep(Step.Precision);
        else if (step == Step.Precision && evaluator.GuidedPhaseComplete)
        {
            evaluator.PausePracticeForConfirmation(true);
            SetStep(Step.Timing);
        }
    }

    private void OnFinished()
    {
        if (step == Step.Chain)
            SetStep(Step.Complete);
        else
        {
            SetStep(Step.StartButton);
            message = "Se interrumpió la pista. Pulsa el botón amarillo para intentarlo otra vez.";
        }
    }

    private void SetStep(Step next)
    {
        switch (step)
        {
            case Step.Knob: referenceKnob.SetResaltado(false); break;
            case Step.Fader: referenceFader.SetResaltado(false); break;
            case Step.Transport: transportButton.SetResaltado(false); break;
            case Step.StartButton: startButton.SetResaltado(false); break;
        }

        step = next;
        switch (step)
        {
            case Step.Welcome:
                message = "Bienvenido a Kinektro. Aprenderemos a usar la consola y cómo jugar el modo GH.";
                break;
            case Step.Knob:
                message = "Conoceremos las interacciones de la consola. Esto es un knob.";
                referenceKnob.SetProximidadColor(1f);
                break;
            case Step.Fader:
                message = "Esto es un fader. Muévelo hacia arriba o hacia abajo.";
                faderStartValue = referenceFader.currentValue;
                referenceFader.SetProximidadColor(1f);
                break;
            case Step.Transport:
                message = "Tenemos los botones de Play, CUE y Loop.";
                transportButton.SetButtonColor(Color.green);
                break;
            case Step.StartButton:
                message = "Vamos a comenzar. Pulsa el botón amarillo de la izquierda de la mesa para jugar.";
                startButton.SetButtonColor(Color.yellow);
                break;
            case Step.Notes:
                message = "Lo que viene son notas. Haz el movimiento del objeto que se ilumine cuando su ícono llegue a la zona de impacto.";
                break;
            case Step.Precision:
                message = "Los faders y los knobs se pintan de verde cuando te acercas al objetivo y de rojo cuando estás lejos. Prueba con el fader.";
                break;
            case Step.Timing:
                message = "Pulsa OK para seguir con el canal 1. En Loop, IN marca la entrada, OUT activa la repetición y FIN deja seguir la canción.";
                break;
            case Step.Chain:
                message = "Acciona el control cuando la nota entre en la zona de impacto. Para Loop, pulsa en IN, OUT y FIN.";
                break;
            case Step.Complete:
                message = "Terminaste el tutorial. Ahora disfruta del juego. Ve al menú y dale a Play para jugar con tu compañero.";
                break;
        }

        Show(message, CanConfirm());
    }

    private void Show(string text, bool confirm)
    {
        if (instructionText.text != text) instructionText.text = text;
        if (okButton.gameObject.activeSelf != confirm) okButton.gameObject.SetActive(confirm);
    }

    private void OnDestroy()
    {
        if (activeTutorial != this) return;
        activeTutorial = null;
        if (evaluator != null)
        {
            evaluator.OnPipelineStarted -= OnRoundStarted;
            evaluator.OnNodeHitEvent -= OnHit;
            evaluator.OnPracticeFinished -= OnFinished;
        }
        if (okButton != null) okButton.onClick.RemoveListener(Confirm);
    }
}
