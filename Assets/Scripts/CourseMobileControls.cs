using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;

/// <summary>
/// Minimal on-screen Android controls for the shortened Frostfall course mission.
/// Add to MissionController. Uses Input System touch and existing Frostfall BaseUnit commands.
/// Does NOT replace the working PlayerController for Editor mouse/keyboard testing.
/// In Editor, tick Preview Mobile In Editor to test the touch-like controls with LMB.
/// </summary>
public sealed class CourseMobileControls : MonoBehaviour
{
    [Header("Scene references (optional: auto-detected)")]
    [SerializeField] private Camera gameCamera;
    [SerializeField] private CommandController patrol;
    [SerializeField] private CourseResourceDelivery delivery;
    [Header("Testing")]
    [SerializeField] private bool previewMobileInEditor = false;
    [Header("Commands")]
    [SerializeField, Range(1f, 4f)] private float squadSpacing = 1.5f;

    private bool multipleSelect;
    private bool attackMode;
    private PlayerController originalMouseController;

    private bool IsMobileMode => Application.isMobilePlatform || previewMobileInEditor;

    private void Start()
    {
        if (gameCamera == null) gameCamera = Camera.main;
        if (patrol == null) patrol = FindFirstObjectByType<CommandController>();
        if (delivery == null) delivery = FindFirstObjectByType<CourseResourceDelivery>();

        if (!IsMobileMode) return;
        // The existing PlayerController assumes Mouse.current exists and processes mouse
        // clicks. Disable only its Update on mobile; Awake has already registered events.
        originalMouseController = FindFirstObjectByType<PlayerController>();
        if (originalMouseController != null)
            originalMouseController.enabled = false;
    }

    private void OnDestroy()
    {
        if (originalMouseController != null)
            originalMouseController.enabled = true;
    }

    private void Update()
    {
        if (!IsMobileMode || gameCamera == null || Time.timeScale == 0f)
            return;

        Vector2 tap;
        if (Application.isMobilePlatform)
        {
            Touchscreen screen = Touchscreen.current;
            if (screen == null || !screen.primaryTouch.press.wasReleasedThisFrame)
                return;
            if ((screen.primaryTouch.position.ReadValue() -
                 screen.primaryTouch.startPosition.ReadValue()).sqrMagnitude > 30f * 30f)
                return;
            tap = screen.primaryTouch.position.ReadValue();
        }
        else
        {
            if (Mouse.current == null || !Mouse.current.leftButton.wasReleasedThisFrame)
                return;
            tap = Mouse.current.position.ReadValue();
        }

        // Ignore the footer and the objective HUD at upper left (bottom-left screen coords).
        if (tap.y < FooterHeight + 14f ||
            (tap.x < 350f && tap.y > Screen.height - 150f))
            return;

        Ray ray = gameCamera.ScreenPointToRay(tap);
        RaycastHit[] hits = Physics.RaycastAll(ray, 500f);
        System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));

        BaseUnit encounteredUnit = null;
        Vector3 groundPoint = Vector3.zero;
        bool foundGround = false;
        int floorLayer = LayerMask.NameToLayer("Floor");

        foreach (RaycastHit hit in hits)
        {
            BaseUnit unit = hit.collider.GetComponentInParent<BaseUnit>();
            if (unit != null && !unit.isDead)
            {
                encounteredUnit = unit;
                break;
            }
            // The ArenaGround is assigned to the existing Floor layer.
            if ((floorLayer >= 0 && hit.collider.gameObject.layer == floorLayer) ||
                hit.collider.name == "ArenaGround")
            {
                groundPoint = hit.point;
                foundGround = true;
                break;
            }
        }

        if (encounteredUnit != null)
        {
            if (encounteredUnit.CompareTag("Player"))
            {
                if (!multipleSelect) DeselectAll();
                if (multipleSelect && encounteredUnit.IsSelected)
                    encounteredUnit.Deselect();
                else if (!encounteredUnit.IsSelected)
                    encounteredUnit.Select();
                attackMode = false;
            }
            else if (attackMode && encounteredUnit is IAttackable target)
            {
                foreach (BaseUnit selected in SelectedAllies())
                    if (selected is BaseAttacker fighter)
                        fighter.Attack(target);
                attackMode = false;
            }
            return;
        }

        if (foundGround)
        {
            // A single tap on ground issues a normal formation move.
            List<BaseUnit> selected = SelectedAllies();
            int columns = Mathf.CeilToInt(Mathf.Sqrt(selected.Count));
            int rows = Mathf.CeilToInt((float)selected.Count / Mathf.Max(1, columns));
            for (int i = 0; i < selected.Count; i++)
            {
                BaseUnit unit = selected[i];
                float dx = (i % columns - (columns - 1) * 0.5f) * squadSpacing;
                float dz = (i / columns - (rows - 1) * 0.5f) * squadSpacing;
                Vector3 target = groundPoint + new Vector3(dx, 0f, dz);
                NavMeshAgent agent = unit.GetComponent<NavMeshAgent>();
                if (agent != null && NavMesh.SamplePosition(target, out NavMeshHit valid, 3f, agent.areaMask))
                    unit.Move(valid.position);
            }
            attackMode = false;
        }
    }

    private float FooterHeight => Mathf.Clamp(Screen.height * 0.105f, 76f, 125f);

    private List<BaseUnit> SelectedAllies()
    {
        var selected = new List<BaseUnit>();
        foreach (BaseUnit unit in FindObjectsByType<BaseUnit>(FindObjectsSortMode.None))
            if (unit != null && !unit.isDead && unit.CompareTag("Player") && unit.IsSelected)
                selected.Add(unit);
        return selected;
    }

    private void DeselectAll()
    {
        foreach (BaseUnit unit in SelectedAllies())
            unit.Deselect();
    }

    private void SelectAll()
    {
        multipleSelect = false;
        attackMode = false;
        foreach (BaseUnit unit in FindObjectsByType<BaseUnit>(FindObjectsSortMode.None))
            if (unit != null && !unit.isDead && unit.CompareTag("Player") && !unit.IsSelected)
                unit.Select();
    }

    private void StopSelected()
    {
        if (patrol != null) patrol.StopSelection();
        else foreach (BaseUnit unit in SelectedAllies()) unit.Stop();
        attackMode = false;
    }

    private void OnGUI()
    {
        if (!IsMobileMode || Time.timeScale == 0f) return;

        float footerH = FooterHeight;
        float margin = Mathf.Max(6f, Screen.width * 0.008f);
        int font = Mathf.Clamp(Mathf.RoundToInt(Screen.height * 0.029f), 15, 29);
        GUIStyle style = new GUIStyle(GUI.skin.button)
        {
            fontSize = font,
            alignment = TextAnchor.MiddleCenter
        };
        GUIStyle caption = new GUIStyle(GUI.skin.label) {fontSize = Mathf.Max(14, font - 4)};

        GUI.Box(new Rect(0, Screen.height - footerH, Screen.width, footerH), "");
        GUI.Label(new Rect(margin, Screen.height - footerH + 2f, 320f, 29f),
            "Выбрано: " + SelectedAllies().Count + (attackMode ? "  •  выбери врага" : ""), caption);

        string[] names = {"Все", multipleSelect ? "Группа ✓" : "Группа", "Патруль", "Сбор", "Стоп", attackMode ? "Цель!" : "Атака"};
        float available = Screen.width - margin * 2;
        float gap = Mathf.Clamp(Screen.width * 0.009f, 6f, 18f);
        float w = (available - gap * (names.Length - 1)) / names.Length;
        float y = Screen.height - footerH + 30f;
        float h = Mathf.Max(38f, footerH - 36f);
        for (int i = 0; i < names.Length; i++)
        {
            Rect rect = new Rect(margin + i * (w + gap), y, w, h);
            if (!GUI.Button(rect, names[i], style)) continue;
            switch (i)
            {
                case 0: SelectAll(); break;
                case 1: multipleSelect = !multipleSelect; attackMode = false; break;
                case 2: if (patrol != null) patrol.StartPatrolForSelection(); break;
                case 3: if (delivery != null) delivery.GatherSelected(); break;
                case 4: StopSelected(); break;
                case 5: attackMode = !attackMode; break;
            }
        }
    }
}
