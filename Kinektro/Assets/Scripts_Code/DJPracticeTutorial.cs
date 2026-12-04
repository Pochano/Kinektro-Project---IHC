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

    private enum Step { Welcome, Knob, Fader, Tempo, Transport, Cue, Loop, ResetTempo, Vinyl, ChannelTwo,
        Crossfader, StartButton, Notes, PrecisionIntro, Precision, Timing, Chain, Complete }
    private Step step;
    private DJPipelineEvaluator evaluator;
    private DJControlVisualConfig noteVisuals;
    private readonly Image[] lessonIcons = new Image[4];
    private Vector2 instructionPosition;
    private Vector2 instructionSize;
    private float faderStartValue;
    private float nextConfirmationTime;
    private bool waitingForRound;
    private int resolvedMixNotes;
    private string message;
    private static DJPracticeTutorial activeTutorial;

    internal static bool IsActive => activeTutorial != null;
    private int MixNoteCount => practiceChart.nodes.Count - evaluator.GuidedStepCount;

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
        noteVisuals = GetComponent<DJPipelineVisualSpawner>()?.visualConfig;
        evaluator.ConfigurePractice(practiceChart);
        evaluator.OnPipelineStarted += OnRoundStarted;
        evaluator.OnNodeHitEvent += OnHit;
        evaluator.OnNodeMissedEvent += OnMiss;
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
        CreateLessonIcons();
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
            SetStep(Step.Tempo);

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
        step == Step.Welcome || step == Step.Knob || step == Step.Tempo || step == Step.Transport || step == Step.Cue ||
        step == Step.Loop || step == Step.ResetTempo || step == Step.Vinyl || step == Step.ChannelTwo ||
        step == Step.Crossfader || step == Step.PrecisionIntro || step == Step.Timing || step == Step.Complete;

    private void Confirm()
    {
        if (!CanConfirm() || evaluator.HeadsetSuspended || Time.unscaledTime < nextConfirmationTime) return;
        nextConfirmationTime = Time.unscaledTime + 0.2f;

        switch (step)
        {
            case Step.Welcome: SetStep(Step.Knob); break;
            case Step.Knob: SetStep(Step.Fader); break;
            case Step.Tempo: SetStep(Step.Transport); break;
            case Step.Transport: SetStep(Step.Cue); break;
            case Step.Cue: SetStep(Step.Loop); break;
            case Step.Loop: SetStep(Step.ResetTempo); break;
            case Step.ResetTempo: SetStep(Step.Vinyl); break;
            case Step.Vinyl: SetStep(Step.ChannelTwo); break;
            case Step.ChannelTwo: SetStep(Step.Crossfader); break;
            case Step.Crossfader: SetStep(Step.StartButton); break;
            case Step.PrecisionIntro:
                SetStep(Step.Precision);
                evaluator.PausePracticeForConfirmation(false);
                break;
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
        resolvedMixNotes = 0;
        SetStep(Step.Notes);
    }

    private void OnHit(PipelineNode note, int level)
    {
        if (step == Step.Notes)
        {
            evaluator.PausePracticeForConfirmation(true);
            SetStep(Step.PrecisionIntro);
        }
        else if (step == Step.Precision && evaluator.GuidedPhaseComplete)
        {
            evaluator.PausePracticeForConfirmation(true);
            SetStep(Step.Timing);
        }
        else if (step == Step.Chain)
        {
            resolvedMixNotes++;
            UpdateMixMessage();
        }
    }

    private void OnMiss(PipelineNode note)
    {
        if (step != Step.Chain) return;
        resolvedMixNotes++;
        UpdateMixMessage();
    }

    private void UpdateMixMessage()
    {
        message = $"Mezcla de práctica · {resolvedMixNotes}/{MixNoteCount}\nSigue la barra. En Loop, pulsa IN, OUT y FIN.";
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

    private void ResaltarDemostracion(Step paso, bool activar)
    {
        DJControlTarget objetivo = paso switch
        {
            Step.Tempo => DJControlTarget.TempoFader_Ch1,
            Step.Cue => DJControlTarget.CueButton_Ch1,
            Step.Loop => DJControlTarget.LoopToggle_Ch1,
            Step.ResetTempo => DJControlTarget.ResetTempo_Ch1,
            Step.Vinyl => DJControlTarget.LoadVinyl_Ch1,
            Step.ChannelTwo => DJControlTarget.VolFader_Ch2,
            Step.Crossfader => DJControlTarget.Crossfader,
            _ => DJControlTarget.None
        };
        IResaltable control = paso == Step.Transport ? transportButton : evaluator.FindMappedControl(objetivo) as IResaltable;
        if (activar) control?.SetProximidadColor(1f);
        else control?.SetResaltado(false);
    }

    private void SetStep(Step next)
    {
        switch (step)
        {
            case Step.Knob: referenceKnob.SetResaltado(false); break;
            case Step.Fader: referenceFader.SetResaltado(false); break;
            case Step.Tempo:
            case Step.Transport:
            case Step.Cue:
            case Step.Loop:
            case Step.ResetTempo:
            case Step.Vinyl:
            case Step.ChannelTwo:
            case Step.Crossfader:
                ResaltarDemostracion(step, false);
                break;
            case Step.StartButton: startButton.SetResaltado(false); break;
        }

        step = next;
        SetLessonIcons(step);
        switch (step)
        {
            case Step.Welcome:
                message = "Bienvenido a Kinektro. Aprenderemos a usar la consola y cómo jugar el modo GH.";
                break;
            case Step.Knob:
                message = "Gira las perillas. L, M y H ajustan graves, medios y agudos. G controla la ganancia.";
                referenceKnob.SetProximidadColor(1f);
                break;
            case Step.Fader:
                message = "Este fader controla el volumen. Muévelo hacia arriba o hacia abajo.";
                faderStartValue = referenceFader.currentValue;
                referenceFader.SetProximidadColor(1f);
                break;
            case Step.Tempo:
                message = "El fader de tempo cambia la velocidad de la pista en la consola.";
                ResaltarDemostracion(step, true);
                break;
            case Step.Transport:
                message = "Pulsa Play para reproducir o pausar el plato de ese canal.";
                ResaltarDemostracion(step, true);
                break;
            case Step.Cue:
                message = "Cue vuelve al inicio del tema y lo reproduce.";
                ResaltarDemostracion(step, true);
                break;
            case Step.Loop:
                message = "Loop repite un fragmento. Pulsa en IN, OUT y FIN siguiendo la barra.";
                ResaltarDemostracion(step, true);
                break;
            case Step.ResetTempo:
                message = "Reset Tempo devuelve la canción a su velocidad original.";
                ResaltarDemostracion(step, true);
                break;
            case Step.Vinyl:
                message = "Cuando veas VINILO, toma el disco de la biblioteca y suéltalo sobre el plato del canal indicado.";
                ResaltarDemostracion(step, true);
                break;
            case Step.ChannelTwo:
                message = "El mismo dibujo puede tener dos colores. Azul es izquierda, canal 1. Naranja es derecha, canal 2.";
                ResaltarDemostracion(step, true);
                break;
            case Step.Crossfader:
                message = "El Crossfader morado mezcla las pistas. A la izquierda oyes el canal 1. A la derecha, el 2.";
                ResaltarDemostracion(step, true);
                break;
            case Step.StartButton:
                message = "Vamos a comenzar. Pulsa el botón amarillo de la izquierda de la mesa para jugar.";
                startButton.SetButtonColor(Color.yellow);
                break;
            case Step.Notes:
                message = "Busca este icono en la barra. Gira la perilla iluminada cuando llegue al centro de la zona de impacto.";
                break;
            case Step.PrecisionIntro:
                message = "El número de la nota es el nivel objetivo. Rojo indica que estás lejos. Verde indica que te acercas. Pulsa OK.";
                break;
            case Step.Precision:
                message = "Ahora desliza el fader hasta el nivel de la nota. La barra espera hasta que lo consigas.";
                break;
            case Step.Timing:
                message = $"Pulsa OK para una mezcla de {MixNoteCount} notas. Sigue el centro de la barra. Si fallas una nota, la música sigue.";
                break;
            case Step.Chain:
                UpdateMixMessage();
                break;
            case Step.Complete:
                message = "Terminaste el tutorial. Ahora disfruta del juego. Ve al menú y dale a Play para jugar con tu compañero.";
                break;
        }

        Show(message, CanConfirm());
    }

    private void CreateLessonIcons()
    {
        var instruction = instructionText.rectTransform;
        instructionPosition = instruction.anchoredPosition;
        instructionSize = instruction.sizeDelta;
        for (int i = 0; i < lessonIcons.Length; i++)
        {
            var iconObject = new GameObject("Icono de nota", typeof(RectTransform), typeof(Image));
            var icon = iconObject.GetComponent<Image>();
            icon.rectTransform.SetParent(instruction.parent, false);
            icon.rectTransform.sizeDelta = new Vector2(48f, 48f);
            icon.preserveAspect = true;
            icon.raycastTarget = false;
            lessonIcons[i] = icon;
        }
    }

    private void SetLessonIcons(Step lesson)
    {
        DJControlTarget[] targets = lesson switch
        {
            Step.Knob => new[] { DJControlTarget.EqLow_Ch1, DJControlTarget.EqMid_Ch1,
                DJControlTarget.EqHigh_Ch1, DJControlTarget.Gain_Ch1 },
            Step.Fader or Step.PrecisionIntro or Step.Precision => new[] { DJControlTarget.VolFader_Ch1 },
            Step.Tempo => new[] { DJControlTarget.TempoFader_Ch1 },
            Step.Transport => new[] { DJControlTarget.PlayButton_Ch1 },
            Step.Cue => new[] { DJControlTarget.CueButton_Ch1 },
            Step.Loop => new[] { DJControlTarget.LoopToggle_Ch1 },
            Step.ResetTempo => new[] { DJControlTarget.ResetTempo_Ch1 },
            Step.Vinyl => new[] { DJControlTarget.LoadVinyl_Ch1 },
            Step.ChannelTwo => new[] { DJControlTarget.VolFader_Ch1, DJControlTarget.VolFader_Ch2 },
            Step.Crossfader => new[] { DJControlTarget.Crossfader },
            Step.Notes => new[] { DJControlTarget.EqHigh_Ch1 },
            _ => System.Array.Empty<DJControlTarget>()
        };

        int shown = 0;
        foreach (var target in targets)
        {
            Sprite sprite = noteVisuals?.GetConfig(target)?.icon;
            if (sprite == null) continue;
            lessonIcons[shown++].sprite = sprite;
        }
        for (int i = 0; i < lessonIcons.Length; i++)
        {
            lessonIcons[i].gameObject.SetActive(i < shown);
            lessonIcons[i].rectTransform.anchoredPosition = new Vector2((i - (shown - 1) * 0.5f) * 60f, 97f);
        }

        var instruction = instructionText.rectTransform;
        instruction.anchoredPosition = shown == 0 ? instructionPosition : new Vector2(instructionPosition.x, -4f);
        instruction.sizeDelta = shown == 0 ? instructionSize : new Vector2(instructionSize.x, 126f);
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
            evaluator.OnNodeMissedEvent -= OnMiss;
            evaluator.OnPracticeFinished -= OnFinished;
        }
        if (okButton != null) okButton.onClick.RemoveListener(Confirm);
    }
}
