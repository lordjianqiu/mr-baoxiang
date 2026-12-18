using System.Collections.Generic;
using UnityEngine;

public sealed partial class AuctionTable
{
    private sealed class Inspectable
    {
        public Transform Model;
        public BoxCollider Hitbox;
        public AuctionLot Lot;
        public Vector3 Home, PickupPosition, LastPosition;
        public Quaternion PickupRotation, LastRotation;
        public float LastMotion, TransitionAt = -1f;
    }

    private readonly Dictionary<BoxCollider, Inspectable> inspectables = new();
    private readonly Dictionary<BoxCollider, AuctionLot> settledHitboxes = new();
    private Inspectable held;
    private int inspectionRound;
    private bool canInspect;

    private void UpdateInspection(AuctionSnapshot state, bool newRoom)
    {
        var active = state?.phase == "auction";
        if (newRoom || state == null)
        {
            foreach (var item in inspectables.Values)
            {
                item.Model.gameObject.SetActive(false);
                Object.Destroy(item.Model.gameObject);
            }
            inspectables.Clear();
            held = null;
        }

        canInspect = active && !state.revealing;
        if (held != null && (!canInspect || inspectionRound != state.round)) ReturnHeld();
        inspectionRound = state?.round ?? 0;
        if (!active) return;

        foreach (var lot in state.intel?.identified ?? System.Array.Empty<AuctionLot>())
        {
            var center = CellCenter(lot.x + lot.width * .5f, lot.z + lot.depth * .5f);
            center.y = .014f;
            var alreadyKnown = false;
            foreach (var item in inspectables.Values)
                if (item.Home == center) { alreadyKnown = true; break; }
            if (alreadyKnown) continue;

            var model = new GameObject(lot.name).transform;
            model.SetParent(root, false);
            model.localPosition = center;
            var unit = Mathf.Min(Cell * .74f, .18f / lot.height);
            Box(model, "Identified footing", Vector3.up * .002f,
                new Vector3(lot.width * Cell * .91f, .006f, lot.depth * Cell * .91f), tileMaterials[lot.tier - 1]);
            Model(model, lot, unit, .008f);
            var height = Mathf.Max(unit * lot.height + .015f, .038f);
            var hitbox = AddLotHitbox(model, lot.width * Cell * .9f, lot.depth * Cell * .9f, height);
            inspectables.Add(hitbox, new Inspectable { Model = model, Hitbox = hitbox, Lot = lot, Home = center });
        }
    }

    private static BoxCollider AddLotHitbox(Transform model, float width, float depth, float height)
    {
        var hitbox = model.gameObject.AddComponent<BoxCollider>();
        hitbox.center = Vector3.up * height * .5f;
        hitbox.size = new Vector3(width, height, depth);
        return hitbox;
    }

    public AuctionLot HoveredLot(Collider collider, out Vector3 anchor)
    {
        anchor = default;
        if (collider is not BoxCollider box || openingStarted >= 0f) return null;
        var lot = revealed
            ? settledHitboxes.TryGetValue(box, out var settled) ? settled : null
            : inspectables.TryGetValue(box, out var identified) ? identified.Lot : null;
        if (lot == null) return null;
        var bounds = box.bounds;
        anchor = new Vector3(bounds.center.x, bounds.max.y, bounds.center.z);
        return lot;
    }

    public bool PickUp(Collider collider)
    {
        if (!canInspect || openingStarted >= 0f || collider is not BoxCollider box || !inspectables.TryGetValue(box, out var item)
            || item.TransitionAt >= 0f) return false;
        if (held != item) ReturnHeld();
        held = item;
        item.PickupPosition = item.LastPosition = item.Model.localPosition;
        item.PickupRotation = item.LastRotation = item.Model.localRotation;
        item.LastMotion = Time.unscaledTime;
        return true;
    }

    public bool MoveHeld(Vector3 worldPosition, Quaternion worldRotation)
    {
        if (held == null) return false;
        var position = root.InverseTransformPoint(worldPosition);
        var rotation = Quaternion.Inverse(root.rotation) * worldRotation;
        held.Model.localPosition = Vector3.Lerp(held.Model.localPosition, position, 1f - Mathf.Exp(-26f * Time.unscaledDeltaTime));
        held.Model.localRotation = Quaternion.Slerp(held.Model.localRotation, rotation, 1f - Mathf.Exp(-26f * Time.unscaledDeltaTime));
        if (Vector3.Distance(position, held.LastPosition) >= .015f || Quaternion.Angle(rotation, held.LastRotation) >= 4)
        {
            held.LastMotion = Time.unscaledTime;
            held.LastPosition = position;
            held.LastRotation = rotation;
        }
        return true;
    }

    public bool PickUpNear(Vector3 position)
    {
        if (!canInspect) return false;
        BoxCollider closest = null;
        var distance = .055f;
        foreach (var item in inspectables.Values)
        {
            if (item.TransitionAt >= 0f) continue;
            var gap = Vector3.Distance(position, item.Hitbox.ClosestPoint(position));
            if (gap > distance) continue;
            closest = item.Hitbox;
            distance = gap;
        }
        return PickUp(closest);
    }

    private void ReturnHeld()
    {
        if (held == null) return;
        held.PickupPosition = held.Model.localPosition;
        held.PickupRotation = held.Model.localRotation;
        held.TransitionAt = Time.unscaledTime;
        held.Hitbox.enabled = false;
        held = null;
    }

    private void AnimateInspection()
    {
        var now = Time.unscaledTime;
        if (held != null && now - held.LastMotion >= 7f) ReturnHeld();
        foreach (var item in inspectables.Values)
        {
            item.Model.gameObject.SetActive(openingStarted < 0f && !revealed);
            if (item.TransitionAt < 0f) continue;
            var t = Mathf.Clamp01((now - item.TransitionAt) / .31f);
            var ease = 1f - (1f - t) * (1f - t);
            item.Model.localPosition = Vector3.Lerp(item.PickupPosition, item.Home, ease)
                + Vector3.up * (.10f * Mathf.Sin(t * Mathf.PI));
            item.Model.localRotation = Quaternion.Slerp(item.PickupRotation, Quaternion.identity, ease);
            if (t >= 1f)
            {
                item.TransitionAt = -1f;
                item.Hitbox.enabled = true;
            }
        }
    }
}
