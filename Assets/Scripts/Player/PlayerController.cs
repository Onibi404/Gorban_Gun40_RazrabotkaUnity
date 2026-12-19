using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

public class PlayerController : MonoBehaviour
{
    [Header("Camera")]
    [SerializeField] private Camera mainCamera;
    [SerializeField] private CameraConfig cameraConfig;
    [Header("Layers")]
    [SerializeField] private LayerMask selectableUnitsLayers;
    [SerializeField] private LayerMask floorLayers;
    [SerializeField] private LayerMask interactableLayers;
    [SerializeField] private RectTransform selectionBox;
    [SerializeField] private Transform cameraMovementTransform;
    // Events
    [Header("Events")]
    public UnitSelectedEvent selectUnitEvent;
    public UnitDeselectEvent deselectUnitEvent;
    public ActionExecuted actionExecuted;
    public ActionClicked actionClicked;
    public MinimapClickEvent minimapClickEvent;
    public ShowResourceAreaEvent showResourceAreaEvent;
    public ShowResourceAreaEvent hideResourceAreaEvent;
    public UnitRecruitedEvent recruitedEvent;
    public UnitDeathEvent unitDeathEvent;
    [Header("Construction Materials")]
    [field: SerializeField] public Material OkPlaceMaterial { get; private set; }
    [field: SerializeField] public Material KoPlaceMaterial { get; private set; }
    [Header("Audio")]
    [SerializeField] private AudioClip invalidAction;
    [Header("Cursor")]
    [SerializeField] private Texture2D defaultCursor;
    [SerializeField] private GameObject moveIndicator;
    [Header("MapLimits")]
    [SerializeField] private GameObject MaxX;
    [SerializeField] private GameObject MaxZ;
    [SerializeField] private GameObject MinX;
    [SerializeField] private GameObject MinZ;


    public float edgeSize = 50f;

    private Vector3 cameraStartPosition;

    // Unit Management
    private List<ISelectable> selectedUnits = new List<ISelectable>(12);
    private Vector2 startingMousePosition;
    public List<CommonActions> playerUnits = new List<CommonActions>(24);
    private List<CommonActions> addedUnits = new(24);
    private float zoom;
    private bool clickOnUI = false;

    // Actions
    private BaseAction selectedAction;

    // Building
    private GameObject placeBuildingInstance;

    private void Awake()
    {
        LoadConfig();
        selectUnitEvent.Register(SelectedUnit);
        deselectUnitEvent.Register(DeselectUnit);
        actionClicked.Register(ActionClicked);
        minimapClickEvent.Register(MinimapClicked);
        recruitedEvent.Register(AddUnit);
        unitDeathEvent.Register(RemoveUnit);
        zoom = mainCamera.transform.localPosition.y;
        cameraStartPosition = cameraMovementTransform.transform.position;
        hideResourceAreaEvent.Raise(null);
    }

    private void Update()
    {
        // A fixed camera keeps the playable area in view.
        // Edge scrolling, arrow-key panning, mouse-wheel zoom, Tab reset,
        // and Space focusing are intentionally disabled.
        DragMouse();
        BuildingPlacement();
        RigthClick();
    }

    private void OnDestroy()
    {
        selectUnitEvent.Unregister(SelectedUnit);
        deselectUnitEvent.Unregister(DeselectUnit);
        actionClicked.Unregister(ActionClicked);
        minimapClickEvent.Unregister(MinimapClicked);
        recruitedEvent.Unregister(AddUnit);
        unitDeathEvent.Unregister(RemoveUnit);
    }

    private void LoadConfig()
    {
        if (PlayerPrefs.HasKey("cameraMovementSpeed"))
        {
            cameraConfig.MoveSpeed *= PlayerPrefs.GetFloat("cameraMovementSpeed");
        }            
    }

    private void SelectedUnit(CommonActions action)
    {
        if (!selectedUnits.Contains(action))
        {
            selectedUnits.Add(action);
        }
    }

    private void DeselectUnit(CommonActions action)
    {
        selectedUnits.Remove(action);
    }

    private void CameraMovement()
    {

        Vector3 dir = Vector3.zero;

        // Keyboard
        if (Keyboard.current.upArrowKey.isPressed)
        {
            dir += cameraMovementTransform.transform.forward;
        }
        if (Keyboard.current.downArrowKey.isPressed)
        {
            dir -= cameraMovementTransform.transform.forward;
        }
        if (Keyboard.current.rightArrowKey.isPressed)
        {
            dir += cameraMovementTransform.transform.right;
        }
        if (Keyboard.current.leftArrowKey.isPressed)
        {
            dir -= cameraMovementTransform.transform.right;
        }

        // Mouse
        if (Mouse.current.position.x.value >= Screen.width - edgeSize)
            dir += cameraMovementTransform.transform.right;
        if (Mouse.current.position.x.value <= edgeSize)
            dir -= cameraMovementTransform.transform.right;
        if (Mouse.current.position.y.value >= Screen.height - edgeSize)
            dir += cameraMovementTransform.transform.forward;
        if (Mouse.current.position.y.value <= edgeSize)
            dir -= cameraMovementTransform.transform.forward;

        // Apply movement
        cameraMovementTransform.transform.position += dir * cameraConfig.MoveSpeed * Time.deltaTime;

        cameraMovementTransform.transform.position = new Vector3(
            Mathf.Clamp(cameraMovementTransform.transform.position.x, MinX.transform.position.x, MaxX.transform.position.x),
            cameraMovementTransform.transform.position.y,
            Mathf.Clamp(cameraMovementTransform.transform.position.z, MinZ.transform.position.z, MaxZ.transform.position.z)
        );

    }

    private void CameraZoom()
    {
        // Check mouse magnitude => wheel is moving
        if(Mouse.current.scroll.magnitude > 0)
        {
            zoom = mainCamera.transform.localPosition.y;
            // Scroll.value => -1 or 1
            float scroll = Mouse.current.scroll.value.y;
            // Need to be framerate indepenendent
            zoom -= scroll * cameraConfig.ZoomSpeed * Time.deltaTime;
            zoom = Mathf.Clamp(zoom, cameraConfig.MinZoom, cameraConfig.MaxZoom);

            // Only update coordinates y and z
            Vector3 pos = mainCamera.transform.localPosition;
            pos.y = zoom;
            pos.z = -zoom;

            // Update camera position
            mainCamera.transform.localPosition = pos;

        }
    }

    private void ResetCameraPosition()
    {
        if (Keyboard.current.tabKey.wasReleasedThisFrame)
        {
            mainCamera.transform.position = cameraStartPosition;
        }
    }

    private void RigthClick()
    {
        if (addedUnits.Any(unit => unit.CompareTag("Enemy"))) return;
        if (selectedUnits.Any(unit => ((CommonActions)unit).CompareTag("Enemy"))) return;

        if (selectedUnits.Count == 0 || EventSystem.current.IsPointerOverGameObject())
        {
            return;
        }

        Ray ray = mainCamera.ScreenPointToRay(Mouse.current.position.ReadValue());
        // IssueRightClick
        if(Mouse.current.rightButton.wasReleasedThisFrame 
            && Physics.Raycast(ray, out RaycastHit hitInfo, float.MaxValue, floorLayers | interactableLayers))
        {
            List<BaseUnit> baseUnits = new List<BaseUnit>(selectedUnits.Count);
            foreach(ISelectable selectable in selectedUnits)
            {
                if(selectable is BaseUnit)
                {
                    baseUnits.Add((BaseUnit)selectable);
                }
            }

            foreach(BaseUnit unit in baseUnits)
            {
                ActionInfo actionInfo = new ActionInfo(unit, hitInfo, baseUnits.IndexOf(unit));
                
                foreach(IAction action in GetAvailableCommands(unit))
                {
                    if (action.CanExecute(actionInfo))
                    {
                        action.Execute(actionInfo);
                        if (action.IsSingleUnitAction) return;
                        break;
                    }
                }
            }
            ShowClickAnimation(hitInfo);
        }
    }

    private void LeftClick()
    {
        if (mainCamera == null) return;        
        Ray cameraRay = mainCamera.ScreenPointToRay(Mouse.current.position.ReadValue());

        if (addedUnits.Count == 0
            && Physics.Raycast(cameraRay, out RaycastHit hit, float.MaxValue, selectableUnitsLayers)
            && hit.collider.TryGetComponent(out ISelectable selectable)
            && selectedAction == null)
        {
            selectable.Select();
        }
        else if(selectedAction != null
            && !EventSystem.current.IsPointerOverGameObject()
            && Physics.Raycast(cameraRay, out hit, float.MaxValue, interactableLayers | floorLayers))
        {
            ExecuteAction(hit);
            ShowClickAnimation(hit);
        }
    }

    private void ShowClickAnimation(RaycastHit hit)
    {
        GameObject clickResponse = Instantiate(
                    moveIndicator,
                    hit.point + Vector3.up * 0.02f,
                    Quaternion.Euler(90, 0, 0)
            );
        clickResponse.GetComponent<MeshRenderer>().material.SetFloat("_StartTime", Time.time);
    }

    private void DragMouse()
    {
        // Avoid error if selection box is not provided
        if (selectionBox == null) return;

        if (Mouse.current.leftButton.wasPressedThisFrame)
        {
            // Start of the possible drag.
            MouseDown();
        }
        else if (Mouse.current.leftButton.isPressed && !Mouse.current.leftButton.wasPressedThisFrame)
        {
            // We are in the drag and drop. Need to show and resize the selection box
            Drag();
        }
        else if (Mouse.current.leftButton.wasReleasedThisFrame)
        {
            // Finish of drag and drop. Select units and hide selection box
            MouseUp();
        }
    }

    // Scene-placed prefabs may raise UnitRecruited in Awake before this controller
    // subscribes to the event. Refresh the selection candidates on drag start.
    private void RefreshSelectableSoldiers()
    {
        playerUnits.RemoveAll(unit => unit == null);
        foreach (BaseUnit unit in FindObjectsByType<BaseUnit>(FindObjectsSortMode.None))
        {
            if (unit != null && unit.isActiveAndEnabled && unit.CompareTag("Player")
                && !playerUnits.Contains(unit))
            {
                playerUnits.Add(unit);
            }
        }
    }

    private void MouseDown()
    {
        startingMousePosition = Mouse.current.position.ReadValue();
        // Take this sample before activating the selection rectangle.
        clickOnUI = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
        RefreshSelectableSoldiers();
        addedUnits.Clear();
        selectionBox.sizeDelta = Vector2.zero;
        selectionBox.gameObject.SetActive(!clickOnUI);
    }

    private void Drag()
    {
        if (selectedAction != null || clickOnUI) return;
        // Compare world-to-screen positions against a rectangle in SCREEN pixels,
        // not against RectTransform.anchoredPosition (which is canvas-local).
        Rect screenRect = ResizeSelectionBox();
        foreach (CommonActions unit in playerUnits)
        {
            if (unit == null || !unit.gameObject.activeInHierarchy || !unit.CompareTag("Player")) continue;

            Vector3 screenPoint = mainCamera.WorldToScreenPoint(unit.transform.position + Vector3.up);
            if (screenPoint.z > 0f && screenRect.Contains(new Vector2(screenPoint.x, screenPoint.y)))
            {
                if (!addedUnits.Contains(unit)) addedUnits.Add(unit);
            }
        }
    }

    private void MouseUp()
    {
        if (!clickOnUI && selectedAction == null &&
            (Keyboard.current == null || !Keyboard.current.leftShiftKey.isPressed))
        {
            ISelectable[] previousSelection = selectedUnits.ToArray();
            foreach (ISelectable item in previousSelection) item.Deselect();
        }

        if (!clickOnUI)
        {
            // Do not turn a completed marquee into another single-unit click.
            if (Vector2.Distance(startingMousePosition, Mouse.current.position.ReadValue()) < 8f)
                LeftClick();
            else if (selectedAction == null)
                Drag(); // include units when the mouse was released quickly

            foreach (ISelectable unit in addedUnits) unit.Select();
        }
        selectionBox.gameObject.SetActive(false);
    }

    private Rect ResizeSelectionBox()
    {
        Vector2 currentMousePosition = Mouse.current.position.ReadValue();
        Vector2 screenMin = Vector2.Min(startingMousePosition, currentMousePosition);
        Vector2 screenMax = Vector2.Max(startingMousePosition, currentMousePosition);

        // The visible marquee must be positioned in its Canvas' local space.
        RectTransform parentRect = selectionBox.parent as RectTransform;
        if (parentRect != null)
        {
            Canvas canvas = selectionBox.GetComponentInParent<Canvas>();
            Camera uiCamera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? canvas.worldCamera : null;
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    parentRect, startingMousePosition, uiCamera, out Vector2 startLocal)
                && RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    parentRect, currentMousePosition, uiCamera, out Vector2 endLocal))
            {
                selectionBox.anchorMin = new Vector2(0.5f, 0.5f);
                selectionBox.anchorMax = new Vector2(0.5f, 0.5f);
                selectionBox.pivot = new Vector2(0.5f, 0.5f);
                selectionBox.anchoredPosition = (startLocal + endLocal) * 0.5f - parentRect.rect.center;
                selectionBox.sizeDelta = new Vector2(
                    Mathf.Abs(endLocal.x - startLocal.x),
                    Mathf.Abs(endLocal.y - startLocal.y));
            }
        }

        return Rect.MinMaxRect(screenMin.x, screenMin.y, screenMax.x, screenMax.y);
    }

    private void ActionClicked(BaseAction actionClicked)
    {
        selectedAction = actionClicked;
        if(selectedAction.CursorIcon != null)
        {
            Cursor.SetCursor(selectedAction.CursorIcon, Vector2.zero, CursorMode.Auto);
        }
        if (!selectedAction.UseClickToExecute)
        {
            ExecuteAction(new RaycastHit());
        }
        else if(actionClicked is BuildBuildingAction)
        {
            placeBuildingInstance = Instantiate(((BuildBuildingAction)actionClicked).PlaceBuilding);
            if(((BuildBuildingAction)actionClicked).BuildingToBuild.UnitPrefab.GetComponent<ProductionBuilding>() != null)
            {
                showResourceAreaEvent.Raise(((BuildBuildingAction)actionClicked).BuildingToBuild.UnitPrefab.GetComponent<ProductionBuilding>().Resource);
            }            
        }
    }

    private void MinimapClicked(MinimapEventInfo info)
    {
        if ((info.MouseButton == MouseButton.Left && selectedAction != null))
        {
            ExecuteAction(info.RaycastHit);
        }
       /* else if (info.MouseButton == MouseButton.Right)
        {
            if(selectedUnits.All(unit => unit is BaseUnit)){
                ExecuteAction(info.RaycastHit);
            }
        }*/
    }

    private void ExecuteAction(RaycastHit hit)
    {
        bool canExecuteAction = false;

        if(placeBuildingInstance != null)
        {
            Destroy(placeBuildingInstance);
            placeBuildingInstance = null;
            hideResourceAreaEvent.Raise(null);
        }

        List<CommonActions> actions = selectedUnits.Where(unit => unit is CommonActions).Cast<CommonActions>().ToList();
        if (actions.Count == 0) return;
        foreach (CommonActions action in actions)
        {
            ActionInfo actionInfo = new(action, hit, actions.IndexOf(action));
            if(selectedAction == null)
            {
                if(action.Actions.Where(act => act.Name == "Move").Count() != 0)
                {
                    selectedAction = action.Actions.Where(act => act.Name == "Move").First();
                }
                else
                {
                    break;
                }                
            }
            if (selectedAction.CanExecute(actionInfo))
            {
                selectedAction.Execute(actionInfo);
                canExecuteAction = true;
                if (selectedAction.IsSingleUnitAction)
                {
                    break;
                }
            }            
        }

        if (canExecuteAction)
        {

            PlaySound(selectedAction.ExecuteAudio);      
        }
        else
        {
            PlaySound(new List<AudioClip> { invalidAction });
        }

        Cursor.SetCursor(defaultCursor, Vector2.zero, CursorMode.Auto);
        actionExecuted.Raise(selectedAction);

        selectedAction = null;
    }

    private void PlaySound(List<AudioClip> audioClips)
    {
        if(audioClips.Count > 0)
        {
            AudioManager.SetAudioClips(audioClips);
            AudioManager.PlayAudio();
        }       
    }

    private void BuildingPlacement()
    {
        if (placeBuildingInstance == null) return;

        if (Keyboard.current.escapeKey.wasReleasedThisFrame)
        {
            Destroy(placeBuildingInstance);
            hideResourceAreaEvent.Raise(null);
            placeBuildingInstance = null;
            selectedAction = null;
            return;
        }

        Ray cameraRay = mainCamera.ScreenPointToRay(Mouse.current.position.ReadValue());
        if (Physics.Raycast(cameraRay, out RaycastHit hit, float.MaxValue, floorLayers))
        {
            placeBuildingInstance.transform.position = hit.point;
            placeBuildingInstance.GetComponentsInChildren<Renderer>().All(rend => 
                rend.material = selectedAction.CheckRestrictions(hit.point) ? OkPlaceMaterial : KoPlaceMaterial);            
        }
    }

    private void AddUnit(BaseUnit unit)
    {
        if(playerUnits.Contains(unit)) return;
        playerUnits.Add(unit);
    }

    private void RemoveUnit(CommonActions unit)
    {
        if (!playerUnits.Contains(unit)) return;
        playerUnits.Remove(unit);
    }

    private void FocusCameraOnSelectedUnit()
    {
        if(Keyboard.current.spaceKey.wasReleasedThisFrame && selectedUnits.Count > 0)
        {
            Vector3 unitPosition = ((CommonActions)selectedUnits[0]).transform.position;
            cameraMovementTransform.transform.position = new Vector3(
                unitPosition.x, 
                cameraMovementTransform.transform.position.y, 
                unitPosition.z - 18f
            );
        }
    }

    private List<BaseAction> GetAvailableCommands(CommonActions unit)
    {
        ReplaceActions[] overrideCommandsCommands = unit.Actions
            .Where(command => command is ReplaceActions)
            .Cast<ReplaceActions>()
            .ToArray();

        List<BaseAction> allAvailableCommands = new();
        foreach (ReplaceActions overrideCommand in overrideCommandsCommands)
        {
            allAvailableCommands.AddRange(overrideCommand.Commands
                .Where(command => command is not ReplaceActions)
            );
        }

        allAvailableCommands.AddRange(unit.Actions
            .Where(command => command is not ReplaceActions)
        );

        return allAvailableCommands;
    }
}
