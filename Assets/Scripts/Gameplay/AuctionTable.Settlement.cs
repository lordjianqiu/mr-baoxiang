using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

public sealed partial class AuctionTable
{
    private const float SettlementOutlineTime = .85f;
    private static readonly float[] SettlementTimes = { .3f, .6f, 1f, 1.5f, 2f, 3f };
    private SettlementLot[] settlementSteps;
    private int settlementIndex = -1;
    private float settlementElapsed;
    private Mesh settlementOutlineMesh, magnifierMesh;
    private GameObject settlementOutlines;
    private Transform settlementMarker, settlementGlow, innerGlow, outerGlow;
    private readonly Transform[] sparks = new Transform[12];
    private Material amberGlow, redGlow;

    private sealed class SettlementLot
    {
        public readonly AuctionLot Lot;
        public readonly Transform Model;
        public readonly float Height;
        public readonly int Tier, BodyIndices, MarkIndices;

        public SettlementLot(AuctionLot lot, Transform model, float height, int tier, int bodyIndices, int markIndices)
        {
            Lot = lot;
            Model = model;
            Height = height;
            Tier = tier;
            BodyIndices = bodyIndices;
            MarkIndices = markIndices;
        }
    }

    public bool SettlementPlaying => settlementSteps != null && settlementIndex < settlementSteps.Length;
    public int SettlementStep => SettlementPlaying ? settlementIndex + 1 : -1;
    private SettlementLot CurrentSettlement => SettlementPlaying && settlementIndex >= 0 ? settlementSteps[settlementIndex] : null;
    public AuctionLot SettlementFocus => CurrentSettlement?.Lot;
    public Vector3 SettlementAnchor => CurrentSettlement is { } current
        ? current.Model.position + Vector3.up * current.Height : root.position;

    private static int CompareSettlementLots(AuctionLot a, AuctionLot b)
    {
        var tier = a.tier.CompareTo(b.tier);
        if (tier != 0) return tier;
        var row = a.z.CompareTo(b.z);
        return row != 0 ? row : a.x.CompareTo(b.x);
    }

    private void BuildSettlementEffects(bool xr)
    {
        amberGlow = Material(0xFFD174, 0, true);
        redGlow = Material(0xFF642B, 0, true);
        settlementGlow = BidderPart(root, "Price reveal light", Vector3.zero);
        innerGlow = Orbit(settlementGlow, "Inner reveal ring", amberGlow);
        outerGlow = Orbit(settlementGlow, "Outer reveal ring", redGlow);
        for (var index = 0; index < sparks.Length; index++)
        {
            sparks[index] = Box(settlementGlow, "Reveal spark", Vector3.zero, Vector3.one * .01f,
                index % 3 == 0 ? amberGlow : redGlow);
            sparks[index].GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
        }
        settlementGlow.gameObject.SetActive(false);
        if (!xr) return;

        settlementMarker = BidderPart(root, "Lot reveal pointer", Vector3.zero);
        Box(settlementMarker, "Arrow shaft", new Vector3(0, -.041f, 0), new Vector3(.013f, .051f, .011f), revealMaterial);
        foreach (var side in new[] { -1, 1 })
            Box(settlementMarker, "Arrow head", new Vector3(.014f * side, -.061f, 0),
                new Vector3(.011f, .041f, .011f), revealMaterial).localRotation = Quaternion.Euler(0, 0, -45 * side);
        var lens = BidderPart(settlementMarker, "Magnifier", new Vector3(0, .04f, 0));
        lens.gameObject.AddComponent<MeshFilter>().sharedMesh = magnifierMesh = BuildMagnifierRing();
        var lensRenderer = lens.gameObject.AddComponent<MeshRenderer>();
        lensRenderer.sharedMaterial = outlineMaterial;
        lensRenderer.shadowCastingMode = ShadowCastingMode.Off;
        Box(lens, "Magnifier handle", new Vector3(.028f, -.027f, 0), new Vector3(.008f, .026f, .008f), outlineMaterial)
            .localRotation = Quaternion.Euler(0, 0, 43f);
        settlementMarker.gameObject.SetActive(false);
    }

    private static Mesh BuildMagnifierRing()
    {
        const int segments = 24;
        var points = new Vector3[segments * 2];
        var triangles = new List<int>(segments * 6);
        for (var index = 0; index < segments; index++)
        {
            var angle = index * 2 * Mathf.PI / segments;
            var radial = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0);
            var vertex = index * 2;
            var next = (vertex + 2) % points.Length;
            points[vertex] = radial * .022f;
            points[vertex + 1] = radial * .03f;
            triangles.Add(vertex);
            triangles.Add(vertex + 1);
            triangles.Add(next + 1);
            triangles.Add(vertex);
            triangles.Add(next + 1);
            triangles.Add(next);
        }
        return new Mesh { name = "Magnifying lens", vertices = points, triangles = triangles.ToArray() };
    }

    private void BuildSettlementOutlines(List<Vector3> vertices, List<int> triangles)
    {
        settlementOutlineMesh = new Mesh { name = "Unopened lot outlines" };
        settlementOutlineMesh.SetVertices(vertices);
        settlementOutlineMesh.SetTriangles(triangles, 0);
        settlementOutlines = new GameObject("Settlement outlines", typeof(MeshFilter), typeof(MeshRenderer));
        settlementOutlines.transform.SetParent(lotsRoot, false);
        settlementOutlines.GetComponent<MeshFilter>().sharedMesh = settlementOutlineMesh;
        var renderer = settlementOutlines.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = outlineMaterial;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
    }

    private void ResetSettlement()
    {
        settlementSteps = null;
        settlementIndex = -1;
        settlementElapsed = 0;
        if (settlementOutlineMesh != null) Object.Destroy(settlementOutlineMesh);
        settlementOutlineMesh = null;
        settlementOutlines = null;
        FinishSettlementEffects();
    }

    private void ShowOverviewTriangles(int index, int count)
    {
        var submesh = overviewMesh.GetSubMesh(index);
        submesh.indexCount = count;
        overviewMesh.SetSubMesh(index, submesh, MeshUpdateFlags.DontRecalculateBounds);
    }

    public bool SkipSettlement()
    {
        if (!SettlementPlaying) return false;
        var lastTier = -1;
        var firstRemaining = Mathf.Max(0, settlementIndex);
        for (var index = settlementSteps.Length - 1; index >= firstRemaining; index--)
        {
            var step = settlementSteps[index];
            if (step.Tier != lastTier)
            {
                ShowOverviewTriangles(step.Tier, step.BodyIndices);
                lastTier = step.Tier;
            }
            step.Model.localScale = Vector3.one;
            step.Model.gameObject.SetActive(true);
        }
        ShowOverviewTriangles(qualityMaterials.Length, settlementSteps[settlementSteps.Length - 1].MarkIndices);
        CompleteSettlement();
        return true;
    }

    private void AdvanceSettlement(float delta)
    {
        if (!SettlementPlaying) return;
        var current = CurrentSettlement;
        var duration = current == null ? SettlementOutlineTime : SettlementTimes[current.Tier];
        settlementElapsed += delta;
        if (settlementElapsed >= duration)
        {
            if (current != null) current.Model.localScale = Vector3.one;
            settlementElapsed = Mathf.Min(settlementElapsed - duration, .05f);
            settlementIndex++;
            current = CurrentSettlement;
            if (current == null)
            {
                CompleteSettlement();
                return;
            }

            duration = SettlementTimes[current.Tier];
            ShowOverviewTriangles(current.Tier, current.BodyIndices);
            ShowOverviewTriangles(qualityMaterials.Length, current.MarkIndices);
            current.Model.gameObject.SetActive(true);
            if (settlementMarker != null) settlementMarker.gameObject.SetActive(true);
            BeginSettlementGlow(current);
        }
        if (current == null) return;
        var progress = Mathf.Clamp01(settlementElapsed / duration);
        var rise = Mathf.SmoothStep(.18f, 1f, Mathf.Clamp01(progress * 3.5f));
        current.Model.localScale = new Vector3(1f, rise, 1f);
        if (settlementMarker != null)
        {
            var position = SettlementAnchor + Vector3.up * (.127f + Mathf.Sin(progress * Mathf.PI) * .018f);
            settlementMarker.SetPositionAndRotation(position, Quaternion.LookRotation(bidderViewer.position - position));
        }
        if (settlementGlow.gameObject.activeSelf) AnimateSettlementGlow(current, progress);
    }

    private void CompleteSettlement()
    {
        settlementIndex = settlementSteps.Length;
        settlementElapsed = 0;
        settlementOutlines.SetActive(false);
        FinishSettlementEffects();
    }

    private void BeginSettlementGlow(SettlementLot current)
    {
        var red = current.Tier == 5;
        settlementGlow.gameObject.SetActive(current.Tier >= 4);
        outerGlow.gameObject.SetActive(red);
        innerGlow.GetComponent<MeshRenderer>().sharedMaterial = red ? redGlow : amberGlow;
        for (var index = 0; index < sparks.Length; index++)
            sparks[index].gameObject.SetActive(red || index % 3 == 0);
    }

    private void AnimateSettlementGlow(SettlementLot current, float progress)
    {
        var red = current.Tier == 5;
        var radius = Mathf.Max(current.Lot.width, current.Lot.depth) * Cell * .5f;
        var fade = 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((progress - .65f) / .35f));
        settlementGlow.localPosition = current.Model.localPosition + Vector3.up * .019f;
        innerGlow.localScale = Vector3.one * Mathf.Max(.001f, (radius + progress * (red ? .20f : .08f)) * fade);
        outerGlow.localPosition = Vector3.up * .023f;
        outerGlow.localScale = innerGlow.localScale * 1.23f;
        innerGlow.localRotation = Quaternion.Euler(0, progress * 88f, 0);
        outerGlow.localRotation = Quaternion.Euler(0, -progress * 133f, 0);
        for (var index = 0; index < sparks.Length; index++)
        {
            if (!sparks[index].gameObject.activeSelf) continue;
            var angle = index * 2 * Mathf.PI / sparks.Length + progress * .6f;
            var drift = radius + progress * (red ? .21f : .10f);
            var height = Mathf.Sin(progress * Mathf.PI) * (red ? .24f : .09f);
            sparks[index].localPosition = new Vector3(Mathf.Cos(angle) * drift, height * (.66f + index % 4 * .13f), Mathf.Sin(angle) * drift);
            var size = (red ? .017f : .011f) * fade;
            sparks[index].localScale = new Vector3(size, size * (red ? 3.8f : 2f), size);
            sparks[index].localRotation = Quaternion.Euler(19, angle * Mathf.Rad2Deg, 29);
        }
    }

    private void FinishSettlementEffects()
    {
        if (settlementMarker != null) settlementMarker.gameObject.SetActive(false);
        settlementGlow.gameObject.SetActive(false);
    }
}
