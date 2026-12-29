using System;
using System.Collections;
using System.Collections.Generic;
using Gaussians.ThreeD;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.XR;

public sealed class LabRoom : MonoBehaviour
{
    public Transform origin, head, room;
    public GaussiansGroup model;
    public GaussianSplat3DRenderer[] parts;
    public Text guide;
    public WorkshopLevel level;
    public Shader meshScanShader;
    [Tooltip("串流只返回通用 Touch 名称时，自动模式采用无环的 PICO 4 Ultra 手柄。")]
    public PicoGrip.Model controllerModel;
    PicoGrip leftGrip,rightGrip;
    [Serializable] public class Choice {public string label="工坊一楼", scene="Workshop";}
    public Choice[] levels={new Choice()};
    public const float FloorModelZ=-.9f;
    public Vector3 entranceCamera=new(-1.154759f,.223784f,.652419f);
    enum Phase { Loading, Menu, Crossing, Inspect }
    Phase phase;
    readonly List<XRInputSubsystem> inputs=new();
    readonly HashSet<WorkshopLevel.Hazard> found=new();
    XRInputSubsystem tracking;
    InspectionHud hud;
    InspectionCamera photos;
    WorkshopMesh mesh;
    Camera eyes;
    Vector3 baseScale, basePosition, beforeChange, scanCenter;
    readonly FinderPose viewfinder=new();
    enum PhotoState { Idle, Explaining, Reviewing, Result }
    PhotoState photoState;
    readonly List<InspectionCamera.Candidate> candidates=new();
    bool armed, cameraOpen, waitForNeutral, prevConfirm;
    readonly WristPalette palette=new();
    Coroutine review;
    bool previousGrip;
    SheetMode resultMode;
    string observation,recognition;
    float resultTime;
    float floorY, nextFloor, nextTurn, feedbackUntil, nextHint, downAt, menuRepeat, scanRadius;
    bool tracked, placed, preserve, recalibrating, prevReset, prevExit, prevSelect, allowed, loaded;
    int selection, total, hintIndex;
    static bool enterOnArrival;
    System.Threading.Tasks.Task<byte[]> encoded;
    string feedback;
    Color background;
    bool Floor => tracking!=null && tracking.running && (tracking.GetTrackingOriginMode() & TrackingOriginModeFlags.Floor)!=0;

    void Awake()
    {
        eyes=head.GetComponent<Camera>(); background=new Color(.035f,.035f,.035f,1); eyes.backgroundColor=background;
        baseScale=room.localScale; basePosition=room.position;
        floorY=room.TransformPoint(new Vector3(0,0,FloorModelZ)).y;
        float s=level.metersPerUnit;
        room.localScale=baseScale*s;
        var anchor=new Vector3(basePosition.x,floorY,basePosition.z);
        room.position=anchor+(basePosition-anchor)*s;
        leftGrip=new PicoGrip(origin,true,controllerModel);
        rightGrip=new PicoGrip(origin,false,controllerModel);
        hud=new InspectionHud(guide,origin,eyes);
        photos=gameObject.AddComponent<InspectionCamera>();
        mesh=gameObject.AddComponent<WorkshopMesh>();
        mesh.Setup(origin,meshScanShader);
        model.SuspendRendering=true;
        foreach(var p in parts) p.enabled=false;
        if (levels.Length==0) levels=new[]{new Choice{label=level.displayName,scene=SceneManager.GetActiveScene().name}};
        selection=Mathf.Max(0,Array.FindIndex(levels,c=>c.scene==SceneManager.GetActiveScene().name));
        total=level.hazards.FindAll(h=>h.IsReady).Count;
    }
    void OnEnable() => Application.onBeforeRender+=RefreshPoses;
    void OnDisable()
    {
        Application.onBeforeRender-=RefreshPoses;
        leftGrip?.Hide();rightGrip?.Hide();
        if(tracking!=null) tracking.trackingOriginUpdated-=Changed;
        if(photos && hud!=null) CancelShot();
        WorkshopPassthrough.SetVisible(false);
        GaussianWorkshopEffect.Clear();
    }
    void OnDestroy() {leftGrip?.Dispose();rightGrip?.Dispose();hud?.Dispose();}
    void RefreshPoses()
    {
        Track();
#if UNITY_EDITOR
        if(!XRSettings.isDeviceActive)return;
#endif
        // Late poses only. Never consume a button edge twice in a rendered frame.
        bool l=Hand(InputDevices.GetDeviceAtXRNode(XRNode.LeftHand),out var a);
        bool r=Hand(InputDevices.GetDeviceAtXRNode(XRNode.RightHand),out var b);
        leftGrip.Place(tracked && l,a);
        rightGrip.Place(tracked && r,b);
    }
    void LateUpdate()=>hud?.Animate(Time.unscaledTime,Time.unscaledDeltaTime);
    IEnumerator Start()
    {
        hud.Show("等待头显连接");
        while(!tracked) yield return null;
        yield return Calibrate(true);
        SetMenu();
        if(enterOnArrival) {enterOnArrival=false; StartCoroutine(Enter());}
    }
    void Track()
    {
        var h=InputDevices.GetDeviceAtXRNode(XRNode.Head);
        tracked=h.TryGetFeatureValue(CommonUsages.isTracked,out bool valid) && valid;
        if(tracked && h.TryGetFeatureValue(CommonUsages.devicePosition,out var p) && h.TryGetFeatureValue(CommonUsages.deviceRotation,out var q))
            head.SetLocalPositionAndRotation(p,q);
        else
        {
            tracked=false;
#if UNITY_EDITOR
            if(!h.isValid && !UnityEngine.XR.XRSettings.isDeviceActive) {tracked=true; head.localPosition=Vector3.up*1.65f;}
#endif
        }
        if(tracked && preserve)
        {
            var offset=beforeChange-head.position;
            if(Floor) offset.y=floorY-origin.position.y;
            origin.position+=offset; preserve=false;
        }
    }
    void Changed(XRInputSubsystem s)
    {
        if(placed && !preserve) {beforeChange=head.position;preserve=true;}
    }
    void UpdateOrigin()
    {
        if(Time.unscaledTime<nextFloor) return;
        nextFloor=Time.unscaledTime+.35f;
        if(tracking==null || !tracking.running)
        {
            if(tracking!=null) tracking.trackingOriginUpdated-=Changed;
            SubsystemManager.GetSubsystems(inputs);
            tracking=inputs.Find(i=>i.running);
            if(tracking!=null) tracking.trackingOriginUpdated+=Changed;
        }
        if((!placed || recalibrating) && tracking!=null && !Floor) tracking.TrySetTrackingOriginMode(TrackingOriginModeFlags.Floor);
    }
    IEnumerator Calibrate(bool initial)
    {
        recalibrating=true;
        float until=Time.unscaledTime+2;
        while((!Floor || !tracked) && Time.unscaledTime<until) yield return null;
        bool valid=Floor && tracked && head.localPosition.y>=.35f && head.localPosition.y<=2.65f;
        if(valid || initial)
        {
            var entry=room.TransformPoint(entranceCamera);
            origin.rotation=Quaternion.Euler(0,96.702f-head.localEulerAngles.y,0);
            var offset=origin.rotation*head.localPosition;
            origin.position=new Vector3(entry.x-offset.x, valid ? floorY : floorY+1.65f-offset.y,entry.z-offset.z);
            placed=true; preserve=false;
        }
        Say(valid ? $"眼高 {head.localPosition.y:F2} 米 · 已校准" : "未读到地面眼高",2.4f);
        recalibrating=false;
    }
    void SetMenu()
    {
        phase=Phase.Menu; mesh.Acquire(true);
        model.SuspendRendering=true;
        SetBackground(true);
        hud.ChangeMode(false);
        MenuText();
    }
    void SetBackground(bool real)
    {
        bool passthrough=WorkshopPassthrough.SetVisible(real);
        eyes.backgroundColor=passthrough ? Color.clear : background;
    }
    void MenuText()
    {
        hud.Menu(levels[selection].label,levels[selection].scene==SceneManager.GetActiveScene().name?total:-1,levels.Length>1);
    }
    IEnumerator Enter()
    {
        phase=Phase.Crossing; hud.ChangeMode(false); hud.Show("载入工坊");
        if(!loaded)
        {
            foreach(var part in parts)
            {
                part.enabled=true;
                if(!part.HasValidRenderSetup) {SetMenu();hud.Show("工坊模型载入失败");yield break;}
                yield return null;
            }
            loaded=true;
        }
        yield return Calibrate(true);
        found.Clear(); GaussianWorkshopEffect.Clear(); hintIndex=0; cameraOpen=false; hud.Show("");
        yield return Cross(true);
        phase=Phase.Inspect; hud.ChangeMode(true); hud.Progress(0,total);
        Say("按 A 打开相机，扣右扳机拍照",4); nextHint=Time.unscaledTime+level.hintDelay;
    }
    IEnumerator Exit()
    {
        level.ShowBoundary(false,meshScanShader);
        phase=Phase.Crossing; CancelShot(); cameraOpen=false; GaussianWorkshopEffect.Clear();
        hud.ChangeMode(false); hud.Show("");
        yield return Cross(false);
        SetMenu();
    }
    IEnumerator Cross(bool entering)
    {
        scanCenter=room.InverseTransformPoint(head.position);
        SetBackground(true);
        model.SuspendRendering=false;
        float start=Time.unscaledTime;
        while(true)
        {
            float t=Mathf.Clamp01((Time.unscaledTime-start)/2.25f);
            float u=entering?t:1-t;
            // Expand through the occupied room first; the tail also includes distant splats.
            scanRadius=.001f + 19f*u*u + 1200f*Mathf.Pow(u,22);
            SetEffect();
            mesh.Scan(room.TransformPoint(scanCenter),scanRadius*level.metersPerUnit);
            if(t==1) break;
            yield return null;
        }
        mesh.Hide(); mesh.Acquire(!entering); scanRadius=0; SetEffect();
        if(entering) SetBackground(false); else model.SuspendRendering=true;
    }
    void SetEffect()
    {
        var scan=scanRadius>0 ? new Vector4(scanCenter.x,scanCenter.y,scanCenter.z,scanRadius) : Vector4.zero;
        GaussianWorkshopEffect.SetScan(scan);
    }
    void Say(string text,float seconds=3)
    {
        feedback=text; feedbackUntil=Time.unscaledTime+seconds;
    }
    void CancelShot()
    {
        StopProcessing();encoded=null;armed=false;viewfinder.Reset();
        palette.Cancel();waitForNeutral=false;
        photoState=PhotoState.Idle;hud.hands.Clear();hud.ClearPhoto(true);
    }
    void Update()
    {
        GaussianWorkshopEffect.Tick(Time.unscaledTime);
        UpdateOrigin(); Track();
        var right=InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
        var left=InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
        if(!right.TryGetFeatureValue(CommonUsages.trigger,out float pull))
            pull=right.TryGetFeatureValue(CommonUsages.triggerButton,out bool pressed)&&pressed?1:0;
        if(!right.TryGetFeatureValue(CommonUsages.gripButton,out bool gripPressed))
            gripPressed=right.TryGetFeatureValue(CommonUsages.grip,out float gripLoad) && gripLoad>(previousGrip?.35f:.72f);
        bool hand=Hand(right,out var controller);
        bool hasWrist=Hand(left,out var wrist);
        bool buttonAvailable=left.TryGetFeatureValue(CommonUsages.secondaryButton,out bool showTools);
        left.TryGetFeatureValue(CommonUsages.triggerButton,out bool confirm);
        right.TryGetFeatureValue(CommonUsages.primaryButton,out bool select);
        right.TryGetFeatureValue(CommonUsages.secondaryButton,out bool reset);
        left.TryGetFeatureValue(CommonUsages.primaryButton,out bool exit);
        left.TryGetFeatureValue(CommonUsages.primary2DAxis,out Vector2 move);
        right.TryGetFeatureValue(CommonUsages.primary2DAxis,out Vector2 turn);
#if UNITY_EDITOR
        var kb=UnityEngine.InputSystem.Keyboard.current;
        if(kb!=null)
        {
            select|=kb.enterKey.isPressed; reset|=kb.bKey.isPressed; exit|=kb.escapeKey.isPressed;
            if(!XRSettings.isDeviceActive)
            {
                hand=true;pull=kb.spaceKey.isPressed?1:0;
                buttonAvailable=true;gripPressed=kb.rKey.isPressed;showTools=kb.tabKey.isPressed;confirm=kb.eKey.isPressed;
                hasWrist=true; wrist=new Pose(head.localPosition+head.localRotation*new Vector3(-.2f,-.15f,.52f),head.localRotation);
                controller=new Pose(head.localPosition+head.localRotation*new Vector3(.066f,-.087f,.46f),head.localRotation);
                if(UnityEngine.InputSystem.Mouse.current is {} pointer)
                {
                    Vector2 point=pointer.position.ReadValue();
                    var ray=eyes.ScreenPointToRay(point);
                    var pointOnPlane=origin.InverseTransformPoint(ray.GetPoint(.52f));
                    if(showTools)wrist.position=pointOnPlane;
                    else controller.position=pointOnPlane-controller.rotation*FinderPose.Offset;
                }
            }
            move+=new Vector2((kb.dKey.isPressed?1:0)-(kb.aKey.isPressed?1:0),(kb.wKey.isPressed?1:0)-(kb.sKey.isPressed?1:0));
            turn.x+=(kb.rightArrowKey.isPressed?1:0)-(kb.leftArrowKey.isPressed?1:0);
            if(!XRSettings.isDeviceActive && UnityEngine.InputSystem.Mouse.current is {} mouse && mouse.rightButton.isPressed)
            {
                var delta=mouse.delta.ReadValue()*.12f;
                var e=head.localEulerAngles;
                head.localRotation=Quaternion.Euler(Mathf.Clamp(Mathf.DeltaAngle(0,e.x)-delta.y,-80,80),e.y+delta.x,0);
            }
        }
#endif
        float dt=Time.unscaledDeltaTime;
        bool framing=cameraOpen && photoState==PhotoState.Idle;
        bool paper=photoState!=PhotoState.Idle;
        leftGrip.Draw(left,tracked && hasWrist,wrist,paper?.25f:palette.Open?.78f:1,dt);
        rightGrip.Draw(right,tracked && hand,controller,paper?.25f:framing?.66f:1,dt);
        bool a=select&&!prevSelect, b=reset&&!prevReset, x=exit&&!prevExit;
        prevSelect=select;prevReset=reset;prevExit=exit;
        bool accept=confirm&&!prevConfirm;prevConfirm=confirm;
        bool rerecord=gripPressed&&!previousGrip;previousGrip=gripPressed;
        if(phase==Phase.Loading || phase==Phase.Crossing) return;
        if(!tracked) {CancelShot();if(phase==Phase.Menu)hud.ChangeMode(false);hud.Show("头显定位中");return;}
        if(phase==Phase.Menu)
        {
            if(Mathf.Abs(turn.x)>.65f && Time.unscaledTime>menuRepeat)
            {selection=(selection+(turn.x>0?1:-1)+levels.Length)%levels.Length;menuRepeat=Time.unscaledTime+.4f;}
            MenuText();
            hud.MenuStep(turn.y);
            if(a)
            {
                if(levels[selection].scene==SceneManager.GetActiveScene().name) StartCoroutine(Enter());
                else if(Application.CanStreamedLevelBeLoaded(levels[selection].scene))
                {enterOnArrival=true;phase=Phase.Loading;SceneManager.LoadSceneAsync(levels[selection].scene);}
                else hud.Show("关卡尚未加入构建");
            }
            return;
        }
        if(x) {StartCoroutine(Exit());return;}
        if(b && photoState!=PhotoState.Idle)
        {
            CancelShot();Say("重新取景",1.2f);return;
        }
        if(b && !recalibrating && !palette.Open && !showTools) {CancelShot();StartCoroutine(Calibrate(false));}
        if(recalibrating) {hud.Show("读取地面眼高");return;}
        bool idle=photoState==PhotoState.Idle;
        bool toolInput=Wrist(left,hasWrist && idle && allowed,wrist,buttonAvailable,showTools,accept);
        if(toolInput)waitForNeutral=true;
        else if(move.sqrMagnitude<.02f && Mathf.Abs(turn.x)<.3f)waitForNeutral=false;
        if(idle && !waitForNeutral)Move(move,turn);
        allowed=level.Walkable(head.position,out var nearest);
        level.ShowBoundary(!allowed || (head.position-nearest).sqrMagnitude<.35f*.35f,meshScanShader);
        if(!allowed)
        {
            CancelShot();
            var to=head.InverseTransformDirection(nearest-head.position);
            string arrow=Mathf.Abs(to.x)>Mathf.Abs(to.z) ? (to.x>0?"→":"←") : (to.z>0?"↑":"转身");
            hud.Show("超出扫描范围  "+arrow+"  返回可行走区"); SetEffect();return;
        }
        Inspect(right,pull,hand,World(controller),a && !toolInput,rerecord,turn.y);
        SetEffect();
    }
    void Move(Vector2 move,Vector2 turn)
    {
        if(move.sqrMagnitude>.0225f)
        {
            var f=Vector3.ProjectOnPlane(head.forward,Vector3.up).normalized;
            var step=(f*move.y+Vector3.Cross(Vector3.up,f)*move.x)*Mathf.Min(.05f,Time.deltaTime)*1.2f;
            var p=head.position;
            bool inside=level.Walkable(p,out var near);
            bool next=level.Walkable(p+step,out var nextNear);
            if(next || (!inside && (nextNear-p-step).sqrMagnitude<(near-p).sqrMagnitude)) origin.position+=step;
            else if(inside) Say("扫描边界 · 请沿可行走区移动",1.3f);
        }
        if(Mathf.Abs(turn.x)>.7f && Time.unscaledTime>=nextTurn)
        {origin.RotateAround(head.position,Vector3.up,Mathf.Sign(turn.x)*30);nextTurn=Time.unscaledTime+.35f;}
    }
    static bool Hand(InputDevice device,out Pose pose)
    {
        pose=Pose.identity;
        return device.TryGetFeatureValue(CommonUsages.isTracked,out bool ok) && ok &&
               device.TryGetFeatureValue(CommonUsages.devicePosition,out pose.position) &&
               device.TryGetFeatureValue(CommonUsages.deviceRotation,out pose.rotation);
    }
    Pose World(Pose pose)=>new(origin.TransformPoint(pose.position),origin.rotation*pose.rotation);
    static void Tap(InputDevice device,float strength,float duration)
    {
        if(device.isValid && device.TryGetHapticCapabilities(out var caps) && caps.supportsImpulse)
            device.SendHapticImpulse(0,strength,duration);
    }
    void ToggleFinder()
    {
        cameraOpen=!cameraOpen;armed=false;viewfinder.Reset();hud.Finder(cameraOpen);
        feedbackUntil=0;
    }
    bool Wrist(InputDevice left,bool valid,Pose local,bool buttonAvailable,bool button,bool accept)
    {
        bool wasOpen=palette.Open;
        int previous=palette.Choice;
        int chosen=palette.Step(head,World(local),valid,buttonAvailable,button,accept,Time.unscaledDeltaTime);
        if(palette.Choice>=0 && palette.Choice!=previous)Tap(left,.14f,.022f);
        if(chosen>=0)
        {
            if(chosen==0)ToggleFinder();
            else if(chosen==1)
            {
                hud.hands.ToggleGrid();
                Say(hud.hands.Grid?"已打开构图网格":"已隐藏构图网格",1.5f);
            }
            else Hint(true);
            Tap(left,.30f,.044f);
        }
        hud.hands.Radial(palette,cameraOpen,Time.unscaledDeltaTime);
        return wasOpen || palette.Open;
    }
    void Snap(OpticalFinder frame)
    {
        candidates.Clear();
        var centerHit=level.Aim(frame.Sight);
        foreach(var h in level.hazards)
        {
            if(!h.IsReady) continue;
            if(!frame.Project(room,h,eyes.nearClipPlane,eyes.farClipPlane,out var location)) continue;
            var candidate=new InspectionCamera.Candidate{hazard=h,location=location};
            if(h==centerHit)candidates.Insert(0,candidate);else candidates.Add(candidate);
        }
        try {hud.Expose(photos.Capture(eyes,frame,out encoded));}
        catch(Exception ex){Debug.LogException(ex);CancelShot();Say("照片保存失败");return;}
        viewfinder.Reset();
        StartTake();
    }
    void StopProcessing()
    {
        if(review!=null){StopCoroutine(review);review=null;}
        photos.Cancel();
    }
    void StartTake()
    {
        StopProcessing();hud.sheet.ResetTake();
        observation=recognition="";
        downAt=Time.unscaledTime;
        photos.StartVoice();
        photoState=PhotoState.Explaining;
    }
    void Submit()
    {
        // Exactly the final, player-confirmed string. Do not run ASR again.
        string words=photos.Transcript;
        if(!photos.Confirmable)return;
        photoState=PhotoState.Reviewing;
        review=StartCoroutine(photos.Review(new List<InspectionCamera.Candidate>(candidates),encoded,words,(h,msg)=>{
            observation=msg;
            if(h!=null && found.Add(h))
            {
                GaussianWorkshopEffect.AddFound(h.center,h.radii,Time.unscaledTime);
                hud.Progress(found.Count,total);Tap(InputDevices.GetDeviceAtXRNode(XRNode.RightHand),.28f,.085f);
                recognition=(found.Count==total?"巡检完成 · ":"已识别 · ")+h.title;
                resultMode=SheetMode.Found;
            }
            else if(h!=null){recognition="已识别过 · "+h.title;resultMode=SheetMode.Duplicate;}
            else resultMode=SheetMode.Retry;
            photoState=PhotoState.Result;resultTime=Time.unscaledTime;
            nextHint=resultTime+level.hintDelay;
        }));
    }
    void Hint(bool requested)
    {
        var remaining=level.hazards.FindAll(h=>h.IsReady && !found.Contains(h) && !string.IsNullOrWhiteSpace(h.hint));
        if(remaining.Count>0) Say(remaining[hintIndex++ % remaining.Count].hint,6);
        else if(requested) Say(total>0 && found.Count==total?"已找到全部隐患":"暂无提示");
        nextHint=Time.unscaledTime+level.hintDelay;
    }
    void Inspect(InputDevice right,float pull,bool hand,Pose grip,bool select,bool repeat,float scroll)
    {
        float now=Time.unscaledTime;
        if(photoState==PhotoState.Idle && select)
        {
            ToggleFinder();Tap(right,.18f,.025f);
        }
        OpticalFinder frame=default;
        bool want=cameraOpen && photoState==PhotoState.Idle && !palette.Open;
        bool visible=want && hand && viewfinder.Read(head,grip,out frame);
        hud.hands.Frame(visible,frame,pull,Time.unscaledDeltaTime);
        if(!visible || !hud.hands.Ready)
        {
            armed=false;
            if(!visible)viewfinder.Reset();
        }
        else if(pull<.25f) armed=true;
        else if(armed && pull>.72f)
        {
            armed=false;Tap(right,.49f,.042f);Snap(frame);
        }
        if(photoState!=PhotoState.Idle && repeat &&
           !(photoState==PhotoState.Result && resultMode!=SheetMode.Retry))
        {
            StartTake();Tap(right,.20f,.025f);select=false;
        }
        if(photoState==PhotoState.Explaining)
        {
            bool ready=photos.Confirmable;
            bool wasRecording=photos.Recording;
            photos.UpdateVoice((select || now-downAt>=15) && wasRecording);
            var mode=photos.Recording?SheetMode.Listening:photos.Finalizing?SheetMode.Finishing:
                photos.Confirmable?SheetMode.Check:SheetMode.MicError;
            hud.sheet.Present(mode,photos.Transcript,photos.VoiceError,photos.InputLevel,scroll);
            if(select && ready)Submit();
            else if(select && !wasRecording && mode==SheetMode.MicError) StartTake();
            return;
        }
        if(photoState==PhotoState.Reviewing)
        {
            hud.sheet.Present(SheetMode.Streaming,photos.Transcript,photos.LiveObservation,0);
            hud.sheet.Stage(photos.Stage);
            return;
        }
        if(photoState==PhotoState.Result)
        {
            hud.sheet.Present(resultMode,photos.Transcript,observation,0);
            if(resultMode==SheetMode.Retry){if(select)Submit();return;}
            if(select || now-resultTime>5.5f)
            {
                photoState=PhotoState.Idle;encoded=null;review=null;
                hud.ClearPhoto();Say(recognition,3);armed=false;
            }
            return;
        }
        if(palette.Open){hud.Show("");return;}
        if(now>nextHint && now>feedbackUntil) Hint(false);
        hud.Show(now<feedbackUntil?feedback:want&&!visible?(hand?"将右手举到眼前":"正在寻找右手柄"):"");
    }
}
