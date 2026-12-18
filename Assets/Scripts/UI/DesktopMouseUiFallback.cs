using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Guarantees desktop mouse clicks reach scene UGUI even when XR packages alter EventSystem input modules.
/// </summary>
[RequireComponent(typeof(GraphicRaycaster))]
public sealed class DesktopMouseUiFallback : MonoBehaviour
{
    private readonly List<RaycastResult> raycastResults = new();
    private GraphicRaycaster graphicRaycaster;

    private void Awake()
    {
        graphicRaycaster = GetComponent<GraphicRaycaster>();
    }

    private void Update()
    {
        if (Application.isMobilePlatform || !Input.GetMouseButtonDown(0))
            return;

        var eventSystem = EventSystem.current;
        if (eventSystem == null || graphicRaycaster == null)
            return;

        var pointerData = new PointerEventData(eventSystem)
        {
            position = Input.mousePosition,
            button = PointerEventData.InputButton.Left
        };
        raycastResults.Clear();
        graphicRaycaster.Raycast(pointerData, raycastResults);
        if (raycastResults.Count == 0)
            return;

        var target = raycastResults[0].gameObject;
        ExecuteEvents.ExecuteHierarchy(target, pointerData, ExecuteEvents.pointerDownHandler);
        ExecuteEvents.ExecuteHierarchy(target, pointerData, ExecuteEvents.pointerUpHandler);
        ExecuteEvents.ExecuteHierarchy(target, pointerData, ExecuteEvents.pointerClickHandler);
        var selectable = ExecuteEvents.GetEventHandler<ISelectHandler>(target);
        if (selectable != null)
            eventSystem.SetSelectedGameObject(selectable, pointerData);
    }
}
