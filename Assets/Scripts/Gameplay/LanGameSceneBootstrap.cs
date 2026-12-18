using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.XR.Interaction.Toolkit;

/// <summary>
/// Local-only gameplay scene composition. Table placement is intentionally not networked.
/// </summary>
[DefaultExecutionOrder(-100)]
public sealed class LanGameSceneBootstrap : MonoBehaviour
{
    private void Awake()
    {
        CreateTableIfNeeded();
        CreateDesktopCameraIfNeeded();
        if (GetComponent<LanGameUI>() == null)
            gameObject.AddComponent<LanGameUI>();
    }

    private static void CreateDesktopCameraIfNeeded()
    {
        if (Camera.main != null)
            return;

        var cameraObject = new GameObject("PC Spectator Camera");
        cameraObject.tag = "MainCamera";
        cameraObject.transform.position = new Vector3(0f, 1.55f, -2.2f);
        cameraObject.transform.rotation = Quaternion.Euler(28f, 0f, 0f);
        var camera = cameraObject.AddComponent<Camera>();
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0.06f, 0.08f, 0.1f, 1f);
        camera.fieldOfView = 55f;
        cameraObject.AddComponent<AudioListener>();
        cameraObject.AddComponent<PhysicsRaycaster>();
    }

    private static void CreateTableIfNeeded()
    {
        if (GameObject.Find("MR Game Table") != null)
            return;

        var table = GameObject.CreatePrimitive(PrimitiveType.Cube);
        table.name = "MR Game Table";
        table.transform.position = new Vector3(0f, 0.05f, 0f);
        table.transform.localScale = new Vector3(1.2f, 0.1f, 1.2f);

        var renderer = table.GetComponent<Renderer>();
        var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        if (shader != null)
        {
            var material = new Material(shader) { color = new Color(0.08f, 0.23f, 0.3f, 1f) };
            renderer.sharedMaterial = material;
        }

        var body = table.AddComponent<Rigidbody>();
        body.isKinematic = true;
        body.useGravity = false;
        var grab = table.AddComponent<XRGrabInteractable>();
        grab.trackPosition = true;
        grab.trackRotation = false;
        grab.throwOnDetach = false;

        var placeholder = new GameObject("Image Recognition Anchor (Reserved)");
        placeholder.transform.SetParent(table.transform, false);
        placeholder.AddComponent<ImageRecognitionAnchorPlaceholder>();
    }
}

/// <summary>
/// Reserved extension point for future image-recognition table anchoring.
/// </summary>
public sealed class ImageRecognitionAnchorPlaceholder : MonoBehaviour
{
}
