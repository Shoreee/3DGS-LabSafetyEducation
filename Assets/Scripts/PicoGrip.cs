using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR;

// These are just the two skinned controller pairs and color maps from the
// project's PICO Integration 3.4.0 SDK (Assets/Resources/Controller). OpenXR
// owns tracking and input. No mobile loader, controller scripts or extra camera.
public sealed class PicoGrip
{
    public enum Model { Auto, Ultra, Four }
    const string Folder="PicoGrip/";
    static readonly int Visibility=Shader.PropertyToID("_Visibility");
    readonly Transform parent;
    readonly bool left;
    readonly Model preference;
    Transform root;
    Material surface;
    Transform trigger,grip,stick,primary,secondary;
    Vector3 triggerRest,gripRest,stickRest,primaryRest,secondaryRest;
    float pushA,pushB,opacity;
    bool unavailable;

    public PicoGrip(Transform origin,bool isLeft,Model model)
    {
        parent=origin; left=isLeft; preference=model;
    }

    static Model Detect(string name)
    {
        // Enterprise streaming may identify the pair as generic Touch.
        string id=(name??"").ToUpperInvariant().Replace(" ","").Replace("_","");
        if(id.Contains("PICO4") && !id.Contains("PICO4U")) return Model.Four;
        return Model.Ultra;
    }

    void Load(InputDevice device)
    {
        var family=preference;
        if(family==Model.Auto)
        {
            string name=InputDevices.GetDeviceAtXRNode(XRNode.Head).name;
            if(string.IsNullOrEmpty(name) || name.IndexOf("PICO",System.StringComparison.OrdinalIgnoreCase)<0)
                name=device.name;
            family=Detect(name);
        }
        string key=Folder+family;
        var prefab=Resources.Load<GameObject>(key+(left?"Left":"Right"));
        var shader=Resources.Load<Shader>(Folder+"Grip");
        var map=Resources.Load<Texture2D>(key+"Map");
        if(!prefab || !shader || !map)
        {
            unavailable=true;
            Debug.LogError("缺少 PICO 手柄资源 "+key);
            return;
        }
        surface=new Material(shader){mainTexture=map};
        root=Object.Instantiate(prefab,parent,false).transform;
        root.name=left?"PICO · 左手":"PICO · 右手";
        if(root.TryGetComponent<Animator>(out var animation))animation.enabled=false;
        foreach(var t in root.GetComponentsInChildren<Transform>(true))
            t.gameObject.layer=InspectionCamera.HudLayer; // shutter camera excludes the whole hierarchy
        foreach(var r in root.GetComponentsInChildren<Renderer>(true))
        {
            if(r.name.EndsWith("power",System.StringComparison.OrdinalIgnoreCase))
            {r.enabled=false;continue;}
            r.sharedMaterials=new[]{surface};
            r.shadowCastingMode=ShadowCastingMode.Off;
            r.receiveShadows=false;
            r.lightProbeUsage=LightProbeUsage.Off;
            r.reflectionProbeUsage=ReflectionProbeUsage.Off;
            r.allowOcclusionWhenDynamic=false;
        }
        string prefix=left?"SkinL":"SkinR";
        foreach(var t in root.GetComponentsInChildren<Transform>(true))
        {
            if(t.name==prefix+"Trigger"){trigger=t; triggerRest=t.localEulerAngles;}
            if(t.name==prefix+"Grip"){grip=t; gripRest=t.localEulerAngles;}
            if(t.name==prefix+"Joystick"){stick=t; stickRest=t.localEulerAngles;}
            if(t.name==prefix+"X"){primary=t; primaryRest=t.localPosition;}
            if(t.name==prefix+"Y"){secondary=t; secondaryRest=t.localPosition;}
        }
    }
    public void Hide()
    {
        if(root && root.gameObject.activeSelf)root.gameObject.SetActive(false);
        opacity=0;
    }
    public void Place(bool tracked,Pose pose)
    {
        if(!root)return;
        if(!tracked){Hide();return;}
        if(!root.gameObject.activeSelf)root.gameObject.SetActive(true);
        // SDK FBX forward is reversed relative to the grip transform.
        root.SetLocalPositionAndRotation(pose.position,pose.rotation*new Quaternion(0,1,0,0));
    }
    public void Draw(InputDevice device,bool tracked,Pose pose,float visibility,float dt)
    {
        if(!tracked || unavailable){Hide();return;}
        if(!root) Load(device);
        if(!root)return;
        Place(true,pose);
        opacity=Mathf.Lerp(opacity,visibility,1-Mathf.Exp(-dt*20));
        surface.SetFloat(Visibility,opacity);
        device.TryGetFeatureValue(CommonUsages.primary2DAxis,out var axis);
        device.TryGetFeatureValue(CommonUsages.primaryButton,out bool a);
        device.TryGetFeatureValue(CommonUsages.secondaryButton,out bool b);
        device.TryGetFeatureValue(CommonUsages.trigger,out float pull);
        device.TryGetFeatureValue(CommonUsages.grip,out float squeeze);
        if(stick)stick.localEulerAngles=stickRest+new Vector3(-10*axis.y,0,(left?10:-10)*axis.x);
        if(trigger)trigger.localEulerAngles=triggerRest+new Vector3(-15*pull,0,0);
        if(grip)grip.localEulerAngles=gripRest+new Vector3(0,12*squeeze,0);
        pushA=Mathf.MoveTowards(pushA,a?1:0,dt*22);
        pushB=Mathf.MoveTowards(pushB,b?1:0,dt*22);
        Press(primary,primaryRest,pushA);
        Press(secondary,secondaryRest,pushB);
    }
    void Press(Transform key,Vector3 rest,float amount)
    {
        if(key)key.localPosition=rest+key.parent.InverseTransformVector(-root.up*(amount*.0016f));
    }
    public void Dispose()
    {
        if(root)Object.Destroy(root.gameObject);
        if(surface)Object.Destroy(surface);
    }
}
