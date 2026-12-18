using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.XR;
using UnityEngine.XR.Hands;
using UnityEngine.XR.Interaction.Toolkit;
using DeviceSystem = UnityEngine.InputSystem.InputSystem;
using InputController = UnityEngine.InputSystem.XR.XRController;
using InputUsage = UnityEngine.InputSystem.CommonUsages;

[DefaultExecutionOrder(XRInteractionUpdateOrder.k_Controllers)]
public sealed class AuctionXrPointer : XRBaseController
{
    private const InputTrackingState PoseTracking = InputTrackingState.Position | InputTrackingState.Rotation;
    private const float PinchStart = .026f;
    private const float PinchRelease = .042f;
    private enum Source { None, Controller, Hand }

    private readonly List<XRHandSubsystem> handSubsystems = new();
    private XRHandSubsystem hands;
    private bool leftHand, rawPress, rawGrip, pressArmed, pinched;
    private float nextHandCheck;
    private Source source;
    private XRInteractorLineVisual lineVisual;
    private Pose handAim, grasp;
    private Vector3 priorWrist, pinchOffset;

    public XRRayInteractor Ray { get; private set; }
    public bool UsesHand => source == Source.Hand;
    public Vector3 GraspPosition => transform.parent.TransformPoint(grasp.position);
    public Quaternion GraspRotation => transform.parent.rotation * grasp.rotation;

    public void Configure(XRRayInteractor ray, bool isLeftHand)
    {
        Ray = ray;
        leftHand = isLeftHand;
        updateTrackingType = UpdateType.Update;
        ray.enabled = false;
        lineVisual = ray.GetComponent<XRInteractorLineVisual>();
        if (lineVisual != null)
        {
            lineVisual.enabled = false;
            lineVisual.overrideInteractorLineOrigin = false;
            lineVisual.lineOriginOffset = 0f;
        }
        ray.xrController = this;
        ray.rayOriginTransform = transform;
        ray.lineType = XRRayInteractor.LineType.StraightLine;
        ray.blendVisualLinePoints = false;
    }

    protected override void UpdateTrackingInput(XRControllerState state)
    {
        if (Ray == null) return;
        rawPress = rawGrip = false;
        var next = Source.None;
        if (TryController(out var pose)) next = Source.Controller;
        else if (TryHand(out pose)) next = Source.Hand;
        if (source != next)
        {
            // Cancel the previous pointer's UI press when tracking or the input source changes.
            Ray.enabled = false;
            source = next;
            pressArmed = !rawPress;
            if (source != Source.Hand) pinched = false;
            if (Debug.isDebugBuild && source != Source.None)
                Debug.Log($"Auction XR pointer: {(leftHand ? "left" : "right")} {source}.");
        }

        state.isTracked = next != Source.None;
        state.inputTrackingState = state.isTracked ? PoseTracking : InputTrackingState.None;
        if (state.isTracked)
        {
            state.position = pose.position;
            state.rotation = pose.rotation;
        }
        Ray.enabled = state.isTracked;
        if (lineVisual != null) lineVisual.enabled = state.isTracked;
    }

    protected override void UpdateInput(XRControllerState state)
    {
        if (!rawPress) pressArmed = true;
        var pressed = state.isTracked && pressArmed && rawPress;
        state.selectInteractionState.SetFrameState(state.isTracked && (UsesHand ? pressed : rawGrip));
        state.activateInteractionState.SetFrameState(pressed);
        state.uiPressInteractionState.SetFrameState(pressed);
    }

    private bool TryController(out Pose pose)
    {
        var side = leftHand ? InputUsage.LeftHand : InputUsage.RightHand;
        foreach (var device in DeviceSystem.devices)
        {
            if (device is not InputController controller || !controller.enabled ||
                controller.TryGetChildControl<ButtonControl>("triggerPressed") is not { } trigger) continue;
            var usesSide = false;
            foreach (var usage in controller.usages)
                if (usage == side) { usesSide = true; break; }
            if (!usesSide || !TryControllerPose(controller, out pose)) continue;
            rawPress = trigger.isPressed;
            rawGrip = controller.TryGetChildControl<ButtonControl>("gripPressed")?.isPressed == true;
            return true;
        }
        pose = default;
        return false;
    }

    private static bool TryControllerPose(InputController controller, out Pose pose)
    {
        var gripTracked = controller.isTracked.isPressed;
        var aim = controller.TryGetChildControl<InputControl>("pointer");
        if (aim?.TryGetChildControl<IntegerControl>("trackingState") is { } tracking &&
            (gripTracked || aim.TryGetChildControl<ButtonControl>("isTracked")?.isPressed == true) &&
            ((InputTrackingState)tracking.ReadValue() & PoseTracking) == PoseTracking)
        {
            pose = new Pose(aim.GetChildControl<Vector3Control>("position").ReadValue(),
                aim.GetChildControl<QuaternionControl>("rotation").ReadValue());
            return true;
        }
        if (gripTracked && ((InputTrackingState)controller.trackingState.ReadValue() & PoseTracking) == PoseTracking)
        {
            pose = new Pose(controller.devicePosition.ReadValue(), controller.deviceRotation.ReadValue());
            return true;
        }
        pose = default;
        return false;
    }

    private bool TryHand(out Pose pose)
    {
        if (hands?.running != true && Time.unscaledTime >= nextHandCheck)
        {
            hands = null;
            SubsystemManager.GetSubsystems(handSubsystems);
            foreach (var candidate in handSubsystems)
                if (candidate.running) { hands = candidate; break; }
            nextHandCheck = Time.unscaledTime + .5f;
        }
        pose = default;
        if (hands?.running != true) return false;
        var hand = leftHand ? hands.leftHand : hands.rightHand;
        if (!hand.isTracked || !hand.GetJoint(XRHandJointID.IndexTip).TryGetPose(out var tip) ||
            !hand.GetJoint(XRHandJointID.Wrist).TryGetPose(out var wrist)) return false;
        if (!hand.GetJoint(XRHandJointID.IndexDistal).TryGetPose(out var distal) &&
            !hand.GetJoint(XRHandJointID.IndexIntermediate).TryGetPose(out distal)) return false;
        if (!TryFingerAim(tip, distal, out var aim)) return false;

        var hasThumb = hand.GetJoint(XRHandJointID.ThumbTip).TryGetPose(out var thumb);
        if (!hasThumb && pinched) return false;
        rawPress = hasThumb && (tip.position - thumb.position).sqrMagnitude <=
            (pinched ? PinchRelease * PinchRelease : PinchStart * PinchStart);
        grasp = new Pose(hasThumb ? (tip.position + thumb.position) * .5f : tip.position, wrist.rotation);
        if (source == Source.Hand && (pinched || rawPress))
        {
            if (!pinched) pinchOffset = handAim.position - priorWrist;
            // Keep the last aim through the release frame so bending the finger doesn't move the click target.
            aim = new Pose(wrist.position + pinchOffset, handAim.rotation);
        }
        else if (source == Source.Hand)
        {
            var blend = 1f - Mathf.Exp(-32f * Time.unscaledDeltaTime);
            aim = new Pose(Vector3.Lerp(handAim.position, aim.position, blend), Quaternion.Slerp(handAim.rotation, aim.rotation, blend));
        }
        else if (rawPress) pinchOffset = aim.position - wrist.position;

        priorWrist = wrist.position;
        pinched = rawPress;
        handAim = pose = aim;
        return true;
    }

    private static bool TryFingerAim(Pose tip, Pose distal, out Pose aim)
    {
        var forward = tip.position - distal.position;
        if (forward.sqrMagnitude < .000025f)
        {
            aim = default;
            return false;
        }
        forward.Normalize();
        aim = new Pose(tip.position, Quaternion.LookRotation(forward, Mathf.Abs(forward.y) < .98f ? Vector3.up : Vector3.forward));
        return true;
    }
}
