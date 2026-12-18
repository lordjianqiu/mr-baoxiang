using UnityEngine;

public sealed partial class AuctionTable
{
    private const float CrateScale = .65f;
    private const float LidOpenTime = .78f;
    private const float CrateExitTime = 1.13f;
    private const float ScanTime = 1.18f;
    private Transform crate, crateLid, openingScan;
    private Transform vaultOrbits, vaultInnerOrbit, vaultOuterOrbit;
    private Mesh orbitMesh;
    private bool showClosedCrate;
    private float openingStarted = -1f;

    private void BuildOpening()
    {
        orbitMesh = BuildSegmentedOrbit();
        crate = new GameObject("Auction crate").transform;
        crate.SetParent(root, false);
        crate.localPosition = Vector3.up * .003f;
        crate.localScale = Vector3.one * CrateScale;
        Box(crate, "Chest base", new Vector3(0, .027f, 0), new Vector3(.82f, .054f, .52f), frame);
        Box(crate, "Velvet lining", new Vector3(0, .056f, 0), new Vector3(.72f, .012f, .42f), ink);
        foreach (var side in new[] { -1, 1 })
        {
            Box(crate, "Chest wall", new Vector3(0, .138f, side * .232f), new Vector3(.8f, .18f, .035f), frame);
            Box(crate, "Chest wall", new Vector3(side * .381f, .138f, 0), new Vector3(.038f, .18f, .43f), frame);
            Box(crate, "Brass rim", new Vector3(0, .22f, side * .234f), new Vector3(.82f, .02f, .048f), gold);
            Box(crate, "Brass rim", new Vector3(side * .386f, .22f, 0), new Vector3(.048f, .02f, .424f), gold);
            Box(crate, "Jade inlay", new Vector3(0, .109f, side * .252f), new Vector3(.67f, .018f, .014f), jade);
        }
        Box(crate, "Lock", new Vector3(0, .182f, -.26f), new Vector3(.103f, .069f, .024f), gold);
        Box(crate, "Seal crystal", new Vector3(0, .182f, -.28f), new Vector3(.045f, .045f, .015f), outlineMaterial)
            .localRotation = Quaternion.Euler(0, 0, 45f);
        crateLid = new GameObject("Lid hinge").transform;
        crateLid.SetParent(crate, false);
        crateLid.localPosition = new Vector3(0, .236f, .25f);
        Box(crateLid, "Lid", new Vector3(0, .017f, -.25f), new Vector3(.84f, .046f, .53f), frame);
        foreach (var x in new[] { -.267f, .267f })
        {
            Box(crateLid, "Lid strap", new Vector3(x, .041f, -.25f), new Vector3(.034f, .009f, .53f), gold);
            Box(crate, "Body strap", new Vector3(x, .124f, -.252f), new Vector3(.034f, .196f, .012f), gold);
        }

        vaultOrbits = BidderPart(root, "Vault seal", Vector3.up * .012f);
        vaultInnerOrbit = Orbit(vaultOrbits, "Inner gold seal", revealMaterial);
        vaultOuterOrbit = Orbit(vaultOrbits, "Outer jade seal", outlineMaterial);
        openingScan = new GameObject("Full board scan").transform;
        openingScan.SetParent(root, false);
        Box(openingScan, "Sweep beam", new Vector3(0, .012f, 0),
            new Vector3(TableWidth, .004f, .018f), outlineMaterial);
        Box(openingScan, "Sweep band", new Vector3(0, .007f, -.034f),
            new Vector3(TableWidth, .002f, .055f), jade);
        Box(openingScan, "Trailing scan trace", new Vector3(0, .007f, -.093f),
            new Vector3(TableWidth, .002f, .006f), jade);
        foreach (var x in new[] { -TableWidth * .5f, TableWidth * .5f })
            Box(openingScan, "Scanner light", new Vector3(x, .019f, 0),
                new Vector3(.04f, .026f, .078f), revealMaterial);
        openingScan.gameObject.SetActive(false);
    }

    private void AnimateOpening()
    {
        var elapsed = openingStarted < 0f ? float.PositiveInfinity : Time.unscaledTime - openingStarted;
        var animating = elapsed < CrateExitTime + ScanTime;
        if (!animating) openingStarted = -1f;
        var openingCrate = elapsed < CrateExitTime;
        var crateVisible = showClosedCrate || openingCrate;
        crate.gameObject.SetActive(crateVisible);
        vaultOrbits.gameObject.SetActive(crateVisible);
        if (crateVisible)
        {
            var lid = openingCrate ? Mathf.SmoothStep(0, 1, elapsed / LidOpenTime) : 0f;
            var exit = openingCrate ? Mathf.InverseLerp(LidOpenTime, CrateExitTime, elapsed) : 0f;
            crateLid.localRotation = Quaternion.Euler(108f * lid, 0, 0);
            crate.localScale = Vector3.one * (CrateScale * (1f - exit * exit));
            crate.localPosition = Vector3.up * (.003f + .09f * lid + .15f * exit);
            var idleAngle = Time.unscaledTime * 14f;
            vaultInnerOrbit.localRotation = Quaternion.Euler(0, idleAngle + 64f * lid, 0);
            vaultOuterOrbit.localRotation = Quaternion.Euler(0, -idleAngle - 46f * lid, 0);
            vaultInnerOrbit.localScale = Vector3.one * Mathf.Lerp(.38f, .57f, lid);
            vaultOuterOrbit.localScale = Vector3.one * Mathf.Lerp(.44f, .77f, lid);
            vaultInnerOrbit.localPosition = Vector3.up * (.005f + .15f * lid);
        }

        var sweeping = animating && !openingCrate;
        if (sweeping && !openingScan.gameObject.activeSelf) PlayTableCue(root.position, vaultScanCue);
        openingScan.gameObject.SetActive(sweeping);
        if (sweeping)
        {
            var scan = Mathf.InverseLerp(CrateExitTime, CrateExitTime + ScanTime, elapsed);
            openingScan.localPosition = Vector3.forward * Mathf.Lerp(-TableWidth * .5f, TableWidth * .5f, scan);
            openingScan.localScale = new Vector3(1f, 1f, Mathf.Lerp(.18f, 1f, Mathf.Sin(scan * Mathf.PI)));
        }
        if (intelRoot != null) intelRoot.gameObject.SetActive(!animating);
    }

    private Transform Orbit(Transform parent, string title, Material material)
    {
        var ring = new GameObject(title, typeof(MeshFilter), typeof(MeshRenderer));
        ring.transform.SetParent(parent, false);
        ring.GetComponent<MeshFilter>().sharedMesh = orbitMesh;
        var renderer = ring.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        return ring.transform;
    }

    private static Mesh BuildSegmentedOrbit()
    {
        const int segments = 64;
        var points = new Vector3[segments * 2];
        var triangles = new System.Collections.Generic.List<int>(52 * 6);
        for (var i = 0; i < segments; i++)
        {
            var angle = i * 2f * Mathf.PI / segments;
            var direction = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
            points[i * 2] = direction * .965f;
            points[i * 2 + 1] = direction;
            if (i % 16 >= 13) continue;
            var inner = i * 2;
            var next = (inner + 2) % points.Length;
            triangles.Add(inner);
            triangles.Add(next);
            triangles.Add(inner + 1);
            triangles.Add(inner + 1);
            triangles.Add(next);
            triangles.Add(next + 1);
        }
        var mesh = new Mesh { name = "Segmented vault seal", vertices = points, triangles = triangles.ToArray() };
        mesh.RecalculateBounds();
        return mesh;
    }

    private AudioSource[] tableCueSources;
    private int nextCueSource;
    private AudioClip vaultOpenCue, vaultScanCue, bidSealCue, bidRevealCue;

    private void BuildTableCues()
    {
        vaultOpenCue = TableTone("Vault open", .57f, 148f, 370f, .30f);
        vaultScanCue = TableTone("Board scan", .82f, 310f, 740f, .17f);
        bidSealCue = TableTone("Bid sealed", .15f, 565f, 404f, .23f);
        bidRevealCue = TableTone("Bid revealed", .38f, 520f, 805f, .26f);
        tableCueSources = new AudioSource[2];
        for (var index = 0; index < tableCueSources.Length; index++)
        {
            var sound = BidderPart(root, "Table cue", Vector3.zero).gameObject.AddComponent<AudioSource>();
            sound.playOnAwake = false;
            sound.spatialBlend = .75f;
            sound.dopplerLevel = 0f;
            sound.minDistance = 1.2f;
            sound.maxDistance = 6f;
            tableCueSources[index] = sound;
        }
    }

    private void PlayTableCue(Vector3 position, AudioClip clip)
    {
        var source = tableCueSources[nextCueSource];
        nextCueSource = (nextCueSource + 1) % tableCueSources.Length;
        source.Stop();
        source.transform.position = position;
        source.clip = clip;
        source.Play();
    }

    private static AudioClip TableTone(string name, float duration, float low, float high, float volume)
    {
        const int rate = 24000;
        var samples = new float[Mathf.RoundToInt(duration * rate)];
        var phase = 0f;
        for (var sample = 0; sample < samples.Length; sample++)
        {
            var seconds = sample / (float)rate;
            var progress = seconds / duration;
            phase += 2f * Mathf.PI * Mathf.Lerp(low, high, progress) / rate;
            var envelope = Mathf.Min(1f, seconds / .018f) * (1f - progress) * (1f - progress);
            samples[sample] = volume * envelope * (.78f * Mathf.Sin(phase) + .22f * Mathf.Sin(phase * 2.015f));
        }
        var clip = AudioClip.Create(name, samples.Length, 1, rate, false);
        clip.SetData(samples, 0);
        return clip;
    }
}
