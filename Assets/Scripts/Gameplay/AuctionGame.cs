using System;
using System.Collections;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.XR;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.UI;
using TrackedPoseDriver = UnityEngine.InputSystem.XR.TrackedPoseDriver;

public sealed partial class AuctionGame : MonoBehaviour
{
    private static readonly Vector3 DesktopCameraHome = new(0, 2.47f, -3.28f);
    private static readonly Vector3 DesktopCameraAim = new(0, 1.01f, -.06f);
    [SerializeField] private Camera questCamera;
    [SerializeField] private Camera desktopCamera;
    [SerializeField] private GameObject xrOrigin;
    [SerializeField] private EventSystem eventSystem;
    [SerializeField] private Shader litShader;
    [SerializeField] private Shader unlitShader;
    [SerializeField] private string serverAddress = "http://127.0.0.1:8792";
    [SerializeField] private string metaAppId;

    private readonly AuctionApi api = new();
    private AuctionPanel panel;
    private AuctionTable table;
    private AuctionLocalProfiles profiles;
    private AuctionLocalGame single;
    private Transform areaRoot, tableRoot;
    private Camera view;
    private XROrigin trackingOrigin;
    private TrackedPoseDriver headPose;
    private AuctionSnapshot snapshot;
    private bool xr, questAuth, busy, polling, guideLoading, warehouseLoading;
    private bool localMode = true;
    private float nextPoll, deadline;
    private float nextReliefRefresh;
    private float tableHeightOffset;
    private int displayedSeconds = -1;
    private int displayedSettlement = -1;
    private int latestClues;
    private Vector2Int desktopResolution;
    private string status = "";
    private string devId;
#if AUCTION_PICO_PLAYER
    private const bool PicoPlayer = true;
#else
    private const bool PicoPlayer = false;
#endif

    private void Start()
    {
        xr = Application.platform == RuntimePlatform.Android;
        questAuth = xr && !PicoPlayer && (!Debug.isDebugBuild || !string.IsNullOrWhiteSpace(metaAppId));
        if (xr) ConfigureRig();
        xrOrigin.SetActive(xr);
        desktopCamera.gameObject.SetActive(!xr);
        view = xr ? questCamera : desktopCamera;
        var xrModule = eventSystem.GetComponent<XRUIInputModule>();
        xrModule.enabled = xr;
        var desktopModule = eventSystem.GetComponent<InputSystemUIInputModule>();
        if (desktopModule == null) desktopModule = eventSystem.gameObject.AddComponent<InputSystemUIInputModule>();
        desktopModule.enabled = !xr;
        if (!xr) desktopModule.AssignDefaultActions();

        if (xr)
        {
            view.clearFlags = CameraClearFlags.SolidColor;
            view.backgroundColor = Color.clear;
            view.GetComponent<ARCameraManager>().enabled = !PicoPlayer;
#if AUCTION_PICO_PLAYER
            var session = xrOrigin.GetComponentInChildren<ARSession>();
            if (session != null) session.enabled = false;
#endif
        }
        else
        {
            view.clearFlags = CameraClearFlags.SolidColor;
            view.backgroundColor = new Color32(12, 22, 29, 255);
        }

        areaRoot = new GameObject("Auction area").transform;
        areaRoot.SetParent(transform, false);
        areaRoot.gameObject.SetActive(!xr);
        tableRoot = new GameObject("Auction tabletop").transform;
        tableRoot.SetParent(areaRoot, false);
        table = new AuctionTable(tableRoot, litShader, unlitShader, view.transform, xr);
        profiles = new AuctionLocalProfiles();
        single = new AuctionLocalGame(profiles);

        panel = new AuctionPanel(areaRoot, view, xr, PlayerPrefs.GetString("AuctionLanAddress", serverAddress),
            profiles.Active?.name ?? "", questAuth,
            Connect, CreateRoom, JoinRoom, FillRoom, LeaveRoom, Act, Prepare, UseTool, PlaceTable, AdjustTableHeight,
            LoadGuide, table.ShowGuideLot, table.FocusGuideClue, BeginMatch, LoadWarehouse, SellLot, ClaimRelief, SkipSettlement);
        panel.InitializeProfiles(xr, CreateProfile, SwitchProfile, ChangeAvatar, EnterNetwork, EnterLocal, Connect);
        panel.SetProfiles(profiles.All, profiles.Active?.id);
        if (profiles.Active != null) EnterLocal();
        if (xr) StartCoroutine(PlaceWhenTracked());
        else PlaceTable();
        Render();
    }

    private void CreateProfile(string name, int avatar)
    {
        profiles.Create(name, avatar, PlayerPrefs.GetString("AuctionDevelopmentId", ""));
        panel.SetProfiles(profiles.All, profiles.Active.id);
        EnterLocal();
    }

    private void SwitchProfile(string id)
    {
        profiles.Open(id);
        panel.SetProfiles(profiles.All, profiles.Active.id);
        EnterLocal();
    }

    private void ChangeAvatar(int avatar)
    {
        profiles.ChangeAvatar(avatar);
        panel.SetProfiles(profiles.All, profiles.Active.id);
        EnterLocal();
    }

    private void EnterLocal()
    {
        if (busy || profiles.Active == null) return;
        localMode = true;
        api.Token = null;
        panel.SetLocalHome(true);
        panel.SetHome(profiles.Active.Summary(), single.Venues);
        panel.SetGuide(single.Guide);
        Accept(null);
        SetStatus("");
    }

    private void EnterNetwork()
    {
        if (busy || profiles.Active == null) return;
        localMode = false;
        panel.SetLocalHome(false);
        Connect();
    }

    private void ConfigureRig()
    {
        trackingOrigin = xrOrigin.GetComponent<XROrigin>();
        trackingOrigin.RequestedTrackingOriginMode = XROrigin.TrackingOriginMode.Floor;
        headPose = questCamera.GetComponent<TrackedPoseDriver>();
        BindPose(headPose, "<XRHMD>", "centerEyePosition", "centerEyeRotation");
        var trackingSpace = questCamera.transform.parent;
        foreach (var controller in xrOrigin.GetComponentsInChildren<XRController>(true))
        {
            if (!controller.TryGetComponent<XRRayInteractor>(out var ray)) continue;
            controller.enabled = false;
            if (controller.TryGetComponent<TrackedPoseDriver>(out var driver)) driver.enabled = false;
            var left = controller.controllerNode == XRNode.LeftHand;
            var pointer = new GameObject(left ? "Left auction pointer" : "Right auction pointer").AddComponent<AuctionXrPointer>();
            pointer.transform.SetParent(trackingSpace, false);
            pointer.Configure(ray, left);
            inspectionPointers.Add(pointer);
        }
    }

    private static void BindPose(TrackedPoseDriver driver, string device, string position, string rotation)
    {
        driver.positionInput = new InputActionProperty(new InputAction("Position", binding: device + "/" + position,
            expectedControlType: "Vector3"));
        driver.rotationInput = new InputActionProperty(new InputAction("Rotation", binding: device + "/" + rotation,
            expectedControlType: "Quaternion"));
        driver.trackingStateInput = new InputActionProperty(new InputAction("Tracking State", binding: device + "/trackingState",
            expectedControlType: "Integer"));
    }

    private bool HasHeadPose()
    {
        const InputTrackingState pose = InputTrackingState.Position | InputTrackingState.Rotation;
        return ((InputTrackingState)headPose.trackingStateInput.action.ReadValue<int>() & pose) == pose;
    }

    private IEnumerator PlaceWhenTracked()
    {
        yield return null;
        while (!HasHeadPose()) yield return null;
        PlaceTable();
        areaRoot.gameObject.SetActive(true);
#if AUCTION_PICO_PLAYER
        ByteDance.PICO.OpenXR.PassthroughFeature.EnableVideoSeeThrough = true;
#endif
        Debug.Log($"Auction MR: position and rotation tracked. Table placed in {trackingOrigin.CurrentTrackingOriginMode} space.");
        if (!Debug.isDebugBuild) yield break;

        var headStart = view.transform.position;
        var tableStart = areaRoot.position;
        var until = Time.unscaledTime + 25f;
        while (Time.unscaledTime < until && areaRoot.position == tableStart)
        {
            var moved = Vector3.Distance(headStart, view.transform.position);
            if (moved >= .1f && HasHeadPose())
            {
                Debug.Log($"Auction MR: head translated {moved:F2} m while the table stayed fixed.");
                yield break;
            }
            yield return null;
        }
    }

    private void OnApplicationPause(bool paused)
    {
#if AUCTION_PICO_PLAYER
        if (areaRoot != null && areaRoot.gameObject.activeSelf)
            ByteDance.PICO.OpenXR.PassthroughFeature.EnableVideoSeeThrough = !paused;
#endif
    }

    private void PlaceTable()
    {
        if (!xr)
        {
            tableRoot.position = new Vector3(0, .72f, 0);
            view.transform.position = DesktopCameraHome;
            view.transform.LookAt(DesktopCameraAim);
            FitDesktopViewport();
            return;
        }

        if (!HasHeadPose()) return;
        var horizontal = Vector3.ProjectOnPlane(view.transform.forward, Vector3.up);
        var forward = horizontal.sqrMagnitude > .001f ? horizontal.normalized : Vector3.forward;
        var right = Vector3.Cross(Vector3.up, forward);
        var eye = view.transform.position;
        var center = eye + forward * 1.78f;
        center.y = trackingOrigin.CurrentTrackingOriginMode == TrackingOriginModeFlags.Floor
            ? trackingOrigin.transform.position.y + .74f : eye.y - .60f;
        areaRoot.SetPositionAndRotation(center, Quaternion.LookRotation(forward));
        var panelOffset = forward * 1.06f + right * .96f - Vector3.up * .12f;
        panel.Root.SetPositionAndRotation(eye + panelOffset, Quaternion.LookRotation(panelOffset));
    }

    private void AdjustTableHeight(float amount)
    {
        var height = Mathf.Clamp(tableHeightOffset + amount, -.35f, .35f);
        tableRoot.position += Vector3.up * (height - tableHeightOffset);
        tableHeightOffset = height;
    }

    private void Connect()
    {
        if (busy || profiles.Active == null) return;
        var rawAddress = panel.ServerAddress.Trim().TrimEnd('/');
        if (!Uri.TryCreate(rawAddress, UriKind.Absolute, out var address)
            || (address.Scheme != "https" && address.Scheme != "http") || !string.IsNullOrEmpty(address.UserInfo)
            || !string.IsNullOrEmpty(address.Query) || !string.IsNullOrEmpty(address.Fragment)
            || (questAuth && address.Scheme != "https"))
        {
            SetStatus(questAuth ? "Quest 登录需要 HTTPS 服务端地址" : "请输入有效的 HTTP 或 HTTPS 服务端地址");
            return;
        }
        api.Address = rawAddress;
        panel.SetGuide(null);
        devId = profiles.Active.id;
        var login = new AuctionLogin { provider = questAuth ? "quest" : "dev", name = profiles.Active.name, devId = devId };
        if (string.IsNullOrEmpty(login.name))
        {
            SetStatus("请输入昵称");
            return;
        }
        StartCoroutine(Login(login));
    }

    private IEnumerator Login(AuctionLogin login)
    {
        busy = true;
        SetStatus(questAuth ? "正在验证 Quest 账号…" : "正在连接…");
        if (questAuth)
        {
            string error = null;
            yield return AuctionQuestLogin.Collect(metaAppId, login, result => error = result);
            if (error != null)
            {
                busy = false;
                SetStatus(error);
                yield break;
            }
        }

        yield return api.Send<AuctionSession>("/session", JsonUtility.ToJson(login), session =>
        {
            api.Token = session.token;
            PlayerPrefs.SetString("AuctionLanAddress", api.Address);
            PlayerPrefs.Save();
            panel.SetLocalHome(false, true);
            panel.SetHome(session.profile, session.venues);
            panel.SetGuide(session.guide);
            Accept(string.IsNullOrEmpty(session.room?.code) ? null : session.room);
            SetStatus("已连接 · " + session.name);
        }, LoginFailed, PicoPlayer ? 5 : 12);
        busy = false;
        Render();
    }

    private void LoginFailed(long code, string message)
    {
        if (code == 0 && PicoPlayer)
        {
            Debug.LogWarning($"Auction login to {api.Address} failed: {message}");
            if (Uri.TryCreate(api.Address, UriKind.Absolute, out var endpoint))
                message = endpoint.IsLoopback ? "未连上电脑服务 · 请检查 USB 转发" : "未连上局域网服务 · 请检查电脑地址";
        }
        HandleError(code, message);
    }

    private void CreateRoom() => StartCommand("/rooms", "{}");

    private void BeginMatch(AuctionMatchRequest request)
    {
        if (localMode) RunLocal(() => Accept(single.Start(request, Time.unscaledTime)));
        else StartCommand("/match", JsonUtility.ToJson(request));
    }

    private void LoadWarehouse(int page)
    {
        if (localMode) panel.SetWarehouse(single.Warehouse(page));
        else if (!warehouseLoading && !busy) StartCoroutine(ReadWarehouse(page));
    }

    private IEnumerator ReadWarehouse(int page)
    {
        warehouseLoading = true;
        panel.SetWarehouseLoading();
        yield return api.Send<AuctionWarehouse>("/warehouse?page=" + page, null, panel.SetWarehouse, (code, error) =>
        {
            panel.WarehouseFailed(error);
            if (code == 401) HandleError(code, error);
        });
        warehouseLoading = false;
    }

    private void SellLot(int id, int page)
    {
        if (localMode)
            RunLocal(() => { single.Sell(id); panel.SetWarehouse(single.Warehouse(page)); });
        else if (!busy && !warehouseLoading) StartCoroutine(Sale(id, page));
    }

    private void ClaimRelief()
    {
        if (busy || snapshot != null) return;
        if (localMode)
        {
            try
            {
                profiles.ClaimRelief();
                panel.SetHome(profiles.Active.Summary());
                SetStatus("已领取 200,000 金币");
            }
            catch (InvalidOperationException error) { SetStatus(error.Message); }
        }
        else StartCoroutine(ClaimOnlineRelief());
    }

    private IEnumerator ClaimOnlineRelief()
    {
        busy = true;
        SetStatus("正在领取…");
        yield return api.Send<AuctionProfile>("/relief", "{}", profile =>
        {
            panel.SetHome(profile);
            SetStatus("已领取 200,000 金币");
        }, HandleError);
        busy = false;
        Render();
    }

    private IEnumerator Sale(int id, int page)
    {
        busy = true;
        var sold = false;
        SetStatus("正在出售…");
        yield return api.Send<AuctionProfile>("/sell", JsonUtility.ToJson(new AuctionSale { id = id }), profile =>
        {
            panel.SetHome(profile);
            sold = true;
            SetStatus("藏品已售出，金币已到账");
        }, (code, error) =>
        {
            if (code == 401) HandleError(code, error);
            else SetStatus(error);
        });
        busy = false;
        Render();
        if (sold) yield return ReadWarehouse(page);
    }

    private void LoadGuide()
    {
        if (localMode) panel.SetGuide(single.Guide);
        else if (!guideLoading && !string.IsNullOrEmpty(api.Token)) StartCoroutine(FetchGuide());
    }

    private IEnumerator FetchGuide()
    {
        guideLoading = true;
        yield return api.Send<AuctionGuide>("/guide", null, panel.SetGuide, (code, error) =>
        {
            panel.GuideFailed(error);
            if (code == 401) HandleError(code, error);
        });
        guideLoading = false;
    }

    private void FillRoom() => StartCommand("/fill", "{}");

    private void Prepare(string action, string choice) =>
        StartCommand("/prepare", JsonUtility.ToJson(new AuctionOption { action = action, choice = choice }));

    private void UseTool(string tool, string scan)
    {
        if (snapshot?.CanSubmit != true || Seconds() <= 0) return;
        if (localMode) RunLocal(() => { single.UseTool(tool, scan); Accept(single.Snapshot(Time.unscaledTime)); });
        else StartCommand("/tool", JsonUtility.ToJson(new AuctionOption { choice = tool, round = snapshot.round, scan = scan }));
    }

    private void JoinRoom(string code)
    {
        if (code.Trim().Length != 5)
        {
            SetStatus("请输入五位房间码");
            return;
        }
        StartCommand("/join", JsonUtility.ToJson(new AuctionJoin { code = code.Trim() }));
    }

    private void Act(string action, long amount)
    {
        if (snapshot?.CanSubmit != true || Seconds() <= 0) return;
        if (localMode) RunLocal(() =>
        {
            single.Act(action, amount, Time.unscaledTime);
            Accept(single.Snapshot(Time.unscaledTime));
        });
        else StartCommand("/turn", JsonUtility.ToJson(new AuctionTurn { round = snapshot.round, action = action, amount = amount }));
    }

    private void RunLocal(Action operation)
    {
        try
        {
            operation();
            SetStatus("");
        }
        catch (InvalidOperationException error) { SetStatus(error.Message); }
    }

    private void StartCommand(string path, string data)
    {
        if (!busy) StartCoroutine(Command(path, data));
    }

    private IEnumerator Command(string path, string data)
    {
        busy = true;
        SetStatus("正在提交…");
        // Serialize reads and writes so a delayed read cannot replace a freshly confirmed turn.
        while (polling) yield return null;
        if (path == "/leave")
        {
            yield return api.Send<AuctionOk>(path, data, result =>
            {
                panel.SetHome(result.profile);
                Accept(null);
                SetStatus("");
            }, HandleError);
        }
        else
        {
            yield return api.Send<AuctionSnapshot>(path, data, room => { Accept(room); SetStatus(""); }, HandleError);
        }
        busy = false;
        Render();
    }

    private void LeaveRoom()
    {
        if (localMode) EnterLocal();
        else StartCommand("/leave", "{}");
    }

    private void SkipSettlement()
    {
        if (snapshot?.phase != "finished" || !table.SkipSettlement()) return;
        panel.ShowLotHover(null, true, default, default);
        Render();
    }

    private void Update()
    {
        if (!xr && view != null) FitDesktopViewport();
        var roundDuration = snapshot?.roundDurationMs ?? 0;
        var timeLeft = roundDuration > 0 ? (deadline - Time.unscaledTime) * 1000 / roundDuration : 0f;
        table?.Animate(Mathf.Clamp01(timeLeft));
        if (table != null && panel != null)
        {
            if (!xr) FollowSettlementCamera();
            if (snapshot?.phase == "finished" && displayedSettlement != table.SettlementStep) Render();
            UpdateInspectionInput();
        }
        if (panel != null && snapshot == null && Time.unscaledTime >= nextReliefRefresh)
        {
            panel.RefreshRelief();
            nextReliefRefresh = Time.unscaledTime + 5f;
        }
        if (panel == null || snapshot == null || snapshot.phase == "finished") return;
        if (Seconds() != displayedSeconds) Render();
        if (!busy && !polling && Time.unscaledTime >= nextPoll)
        {
            if (localMode)
            {
                single.Tick(Time.unscaledTime);
                Accept(single.Snapshot(Time.unscaledTime));
                nextPoll = Time.unscaledTime + .12f;
            }
            else StartCoroutine(Poll());
        }
    }

    private IEnumerator Poll()
    {
        polling = true;
        yield return api.Send<AuctionSnapshot>("/room", null, room =>
        {
            if (status == "连接中断，正在重试") status = "已恢复连接";
            Accept(room);
        }, (code, message) =>
        {
            if (code == 401 || code == 404) HandleError(code, message);
            else SetStatus("连接中断，正在重试");
        });
        polling = false;
        var pollDelay = snapshot?.revealing == true ? .12f : snapshot?.phase == "auction" ? .25f : .6f;
        nextPoll = Time.unscaledTime + (status == "连接中断，正在重试" ? 2f : pollDelay);
    }

    private void Accept(AuctionSnapshot room)
    {
        var phaseChanged = room?.code != snapshot?.code || room?.phase != snapshot?.phase;
        if (phaseChanged || room?.round != snapshot?.round) latestClues = 0;
        if (!phaseChanged && room?.phase == "auction")
        {
            var delta = ClueCount(room.intel) - ClueCount(snapshot.intel);
            if (delta > 0) latestClues = delta;
        }
        snapshot = room;
        var remaining = room?.phase == "waiting" ? room.lobbyRemainingMs : room?.remainingMs ?? 0;
        deadline = Time.unscaledTime + remaining / 1000f;
        table.Show(room);
        Render();
    }

    private void FitDesktopViewport()
    {
        var size = new Vector2Int(Screen.width, Screen.height);
        if (desktopResolution == size || size.x < 1 || size.y < 1) return;
        desktopResolution = size;
        var scale = Mathf.Min(size.x / 1366f, size.y / 768f);
        var sceneWidth = size.x - AuctionPanel.DesktopSidebarWidth * scale;
        view.rect = new Rect(0f, 0f, sceneWidth / size.x, 1f);
        var aspect = sceneWidth / size.y;
        var verticalFov = 2f * Mathf.Atan(Mathf.Tan(27f * Mathf.Deg2Rad) / aspect) * Mathf.Rad2Deg;
        view.fieldOfView = Mathf.Max(42f, verticalFov);
    }

    private void FollowSettlementCamera()
    {
        var position = DesktopCameraHome;
        var aim = DesktopCameraAim;
        if (table.SettlementFocus != null)
        {
            var focus = table.SettlementAnchor;
            position += new Vector3(focus.x * .48f, -.21f, .34f + focus.z * .17f);
            aim = Vector3.Lerp(DesktopCameraAim, focus, .75f);
        }
        var blend = 1f - Mathf.Exp(-10f * Time.unscaledDeltaTime);
        view.transform.position = Vector3.Lerp(view.transform.position, position, blend);
        var rotation = Quaternion.LookRotation(aim - view.transform.position);
        view.transform.rotation = Quaternion.Slerp(view.transform.rotation, rotation, blend);
    }

    private static int ClueCount(AuctionIntel intel) => (intel?.outlines?.Length ?? 0) + (intel?.qualities?.Length ?? 0);

    private void HandleError(long code, string error)
    {
        if (code == 401 && !string.IsNullOrEmpty(api.Token))
        {
            api.Token = null;
            Accept(null);
        }
        else if (code == 404 && snapshot != null)
        {
            Accept(null);
        }
        SetStatus(error);
    }

    private void SetStatus(string message)
    {
        status = message;
        Render();
    }

    private int Seconds() => Mathf.Max(0, Mathf.CeilToInt(deadline - Time.unscaledTime));

    private void Render()
    {
        displayedSeconds = Seconds();
        displayedSettlement = table.SettlementStep;
        panel.Show((localMode && profiles.Active != null) || !string.IsNullOrEmpty(api.Token),
            snapshot, busy, status, displayedSeconds, latestClues, displayedSettlement, table.SettlementFocus);
    }

    private void OnDestroy()
    {
        panel?.Dispose();
        table?.Dispose();
    }
}
