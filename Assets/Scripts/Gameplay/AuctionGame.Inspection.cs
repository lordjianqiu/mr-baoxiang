using System.Collections.Generic;
using UnityEngine;
using Mouse = UnityEngine.InputSystem.Mouse;

public sealed partial class AuctionGame
{
    private readonly List<AuctionXrPointer> inspectionPointers = new(2);
    private AuctionXrPointer heldPointer;
    private bool heldWithMouse, heldWithHand, heldNearHand;

    private void UpdateInspectionInput()
    {
        if (table.SettlementPlaying)
        {
            panel.ShowLotHover(xr ? table.SettlementFocus : null, true, table.SettlementAnchor + Vector3.up * .17f, default);
            return;
        }
        var finished = snapshot?.phase == "finished";
        var auction = snapshot?.phase == "auction";
        if (!auction && !finished)
        {
            panel.ShowLotHover(null, false, default, default);
            return;
        }
        var canPickUp = auction && !snapshot.revealing;
        if (!xr)
        {
            var mouse = Mouse.current;
            var cursor = mouse?.position.ReadValue() ?? default;
            var hit = default(RaycastHit);
            if (mouse != null && view.pixelRect.Contains(cursor) && !eventSystem.IsPointerOverGameObject())
                Physics.Raycast(view.ScreenPointToRay(cursor), out hit, 12f);
            var lot = table.HoveredLot(hit.collider, out var anchor);
            panel.ShowLotHover(lot, finished, anchor, cursor);
            if (canPickUp && mouse != null && mouse.leftButton.wasPressedThisFrame && table.PickUp(hit.collider))
                heldWithMouse = true;
            if (canPickUp && heldWithMouse && mouse != null)
            {
                var mouseRotation = Quaternion.AngleAxis(cursor.x * .14f, Vector3.up);
                if (!table.MoveHeld(view.transform.position + view.transform.forward * .95f + view.transform.right * -.18f, mouseRotation))
                    heldWithMouse = false;
            }
            return;
        }

        AuctionLot hovered = null;
        var hoverAnchor = Vector3.zero;
        var hoverDistance = float.PositiveInfinity;
        foreach (var pointer in inspectionPointers)
        {
            var ray = pointer.Ray;
            if (!ray.isActiveAndEnabled) continue;
            ray.TryGetCurrentRaycast(out var hit, out _, out _, out _, out var ui);
            if (!ui && hit.HasValue)
            {
                var candidate = table.HoveredLot(hit.Value.collider, out var anchor);
                if (candidate != null && hit.Value.distance < hoverDistance)
                {
                    hovered = candidate;
                    hoverAnchor = anchor;
                    hoverDistance = hit.Value.distance;
                }
            }
            if (!canPickUp || ui || !pointer.uiPressInteractionState.activatedThisFrame) continue;
            var near = pointer.UsesHand && table.PickUpNear(pointer.GraspPosition);
            if (!near && (!hit.HasValue || !table.PickUp(hit.Value.collider))) continue;
            heldPointer = pointer;
            heldWithHand = pointer.UsesHand;
            heldNearHand = near;
        }
        panel.ShowLotHover(hovered, finished, hoverAnchor, default);
        if (heldPointer == null) return;
        if (!canPickUp || !heldPointer.Ray.isActiveAndEnabled || !heldPointer.uiPressInteractionState.active || heldWithHand != heldPointer.UsesHand)
        {
            heldPointer = null;
            return;
        }
        var aim = heldPointer.transform;
        var position = heldNearHand ? heldPointer.GraspPosition : aim.position + aim.forward * .27f;
        var rotation = heldWithHand ? heldPointer.GraspRotation : aim.rotation;
        if (!table.MoveHeld(position, rotation)) heldPointer = null;
    }
}
