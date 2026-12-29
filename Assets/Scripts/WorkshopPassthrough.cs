using System;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features;
using UnityEngine.XR.OpenXR.NativeTypes;

#if UNITY_EDITOR
[UnityEditor.XR.OpenXR.Features.OpenXRFeature(UiName="Workshop passthrough", Company="JewelleryLab",
    BuildTargetGroups=new[]{UnityEditor.BuildTargetGroup.Standalone}, Version="1.0.0",
    FeatureId=WorkshopPassthrough.Id, OpenxrExtensionStrings="XR_FB_passthrough")]
#endif
public sealed class WorkshopPassthrough : OpenXRFeature
{
    public const string Id="cn.jewellerylab.workshop.passthrough";
    // OpenXR uses the platform calling convention. The Windows player is x64 Mono.
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] delegate int GetProc(ulong instance,IntPtr name,out IntPtr fn);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] delegate int EndFrame(ulong session,ref FrameInfo info);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] delegate int CreatePass(ulong session,ref PassInfo info,out ulong handle);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] delegate int CreateLayer(ulong session,ref LayerInfo info,out ulong handle);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] delegate int HandleOp(ulong handle);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] delegate int EnumModes(ulong instance,ulong system,int view,uint capacity,out uint count,IntPtr modes);

    [StructLayout(LayoutKind.Sequential)] struct FrameInfo { public int type; public IntPtr next; public long time; public int blend; public uint count; public IntPtr layers; }
    [StructLayout(LayoutKind.Sequential)] struct PassInfo { public int type; public IntPtr next; public ulong flags; }
    [StructLayout(LayoutKind.Sequential)] struct LayerInfo { public int type; public IntPtr next; public ulong pass,flags; public int purpose; }
    [StructLayout(LayoutKind.Sequential)] struct Underlay { public int type; public IntPtr next; public ulong flags,space,layer; }
    [StructLayout(LayoutKind.Sequential)] struct Projection { public int type; public IntPtr next; public ulong flags,space; public uint count; public IntPtr views; }

    static GetProc upstream;
    static EndFrame end;
    static readonly GetProc GetHook=Resolve;
    static readonly EndFrame EndHook=Submit;
    static readonly object Gate=new();
    static ulong instanceId, pass, layer;
    static IntPtr underlay, projection, list;
    const int MaxLayers=32;
    static HandleOp destroyLayer,destroyPass,start,pause;
    static bool alphaAvailable;
    static volatile bool visible, requested;
    public static bool Available => layer!=0 || alphaAvailable;

    protected override IntPtr HookGetInstanceProcAddr(IntPtr func)
    {
        upstream=Marshal.GetDelegateForFunctionPointer<GetProc>(func);
        return Marshal.GetFunctionPointerForDelegate(GetHook);
    }
    static int Resolve(ulong instance,IntPtr name,out IntPtr fn)
    {
        int result=upstream(instance,name,out fn);
        if(result==0 && fn!=IntPtr.Zero && Marshal.PtrToStringAnsi(name)=="xrEndFrame")
        {
            end=Marshal.GetDelegateForFunctionPointer<EndFrame>(fn);
            fn=Marshal.GetFunctionPointerForDelegate(EndHook);
        }
        return result;
    }
    static T Proc<T>(string name) where T:Delegate
    {
        IntPtr text=Marshal.StringToHGlobalAnsi(name);
        try { return upstream(instanceId,text,out var fn)==0 && fn!=IntPtr.Zero ? Marshal.GetDelegateForFunctionPointer<T>(fn) : null; }
        finally { Marshal.FreeHGlobal(text); }
    }
    protected override bool OnInstanceCreate(ulong instance) { instanceId=instance; return true; }
    protected override void OnSystemChange(ulong system)
    {
        alphaAvailable=false;
        var enumerate=Proc<EnumModes>("xrEnumerateEnvironmentBlendModes");
        if(system==0 || enumerate==null || enumerate(instanceId,system,2,0,out uint count,IntPtr.Zero)!=0 || count==0) return;
        var data=Marshal.AllocHGlobal(checked((int)count*4));
        try
        {
            if(enumerate(instanceId,system,2,count,out count,data)==0)
                for(int i=0;i<count;i++) alphaAvailable |= Marshal.ReadInt32(data,4*i)==3;
        }
        finally { Marshal.FreeHGlobal(data); }
    }
    protected override void OnSessionBegin(ulong session)
    {
        if (OpenXRRuntime.IsExtensionEnabled("XR_FB_passthrough") && layer==0)
        {
            var makePass=Proc<CreatePass>("xrCreatePassthroughFB");
            var makeLayer=Proc<CreateLayer>("xrCreatePassthroughLayerFB");
            destroyPass=Proc<HandleOp>("xrDestroyPassthroughFB"); destroyLayer=Proc<HandleOp>("xrDestroyPassthroughLayerFB");
            start=Proc<HandleOp>("xrPassthroughStartFB"); pause=Proc<HandleOp>("xrPassthroughPauseFB");
            var info=new PassInfo { type=1000118001 };
            if(makePass!=null && makeLayer!=null && start!=null && pause!=null && destroyPass!=null && destroyLayer!=null && makePass(session,ref info,out pass)==0)
            {
                var li=new LayerInfo {type=1000118002,pass=pass,flags=1,purpose=0};
                if(makeLayer(session,ref li,out layer)==0)
                {
                    underlay=Marshal.AllocHGlobal(Marshal.SizeOf<Underlay>());
                    Marshal.StructureToPtr(new Underlay {type=1000118003,layer=layer},underlay,false);
                    projection=Marshal.AllocHGlobal(Marshal.SizeOf<Projection>());
                    list=Marshal.AllocHGlobal(IntPtr.Size*(MaxLayers+1));
                }
                else {destroyPass(pass); pass=0; layer=0;}
            }
        }
        SetVisible(requested);
    }
    public static bool SetVisible(bool value)
    {
        requested=value;
        lock(Gate)
        {
            if(!Available) return false;
            if(layer!=0 && value!=visible)
            {
                if(value && start(pass)!=0) return false;
                if(!value) pause(pass);
            }
            if(alphaAvailable) SetEnvironmentBlendMode(value ? XrEnvironmentBlendMode.AlphaBlend : XrEnvironmentBlendMode.Opaque);
            visible=value;
            return value;
        }
    }
    static int Submit(ulong session,ref FrameInfo original)
    {
        lock(Gate)
        {
            if(!visible || layer==0 || original.count==0 || original.count>MaxLayers) return end(session,ref original);
            var f=original;
            Marshal.WriteIntPtr(list,underlay);
            bool foundProjection=false;
            for(int i=0;i<f.count;i++)
            {
                var p=Marshal.ReadIntPtr(f.layers,i*IntPtr.Size);
                if(!foundProjection && p!=IntPtr.Zero && Marshal.ReadInt32(p)==35)
                {
                    var value=Marshal.PtrToStructure<Projection>(p);
                    value.flags |= 2; // XR_COMPOSITION_LAYER_BLEND_TEXTURE_SOURCE_ALPHA_BIT
                    Marshal.StructureToPtr(value,projection,false);
                    p=projection; foundProjection=true;
                }
                Marshal.WriteIntPtr(list,(i+1)*IntPtr.Size,p);
            }
            if(!foundProjection) return end(session,ref original);
            f.layers=list; f.count++;
            return end(session,ref f);
        }
    }
    protected override void OnSessionEnd(ulong session)
    {
        bool wanted=requested;
        SetVisible(false); requested=wanted;
    }
    protected override void OnSessionDestroy(ulong session)
    {
        lock(Gate)
        {
            visible=false;
            if(layer!=0) destroyLayer(layer);
            if(pass!=0) destroyPass(pass);
            foreach(var p in new[]{underlay,projection,list}) if(p!=IntPtr.Zero) Marshal.FreeHGlobal(p);
            layer=pass=0; projection=list=underlay=IntPtr.Zero;
        }
    }
    protected override void OnInstanceDestroy(ulong instance) {alphaAvailable=false; instanceId=0;}
}
