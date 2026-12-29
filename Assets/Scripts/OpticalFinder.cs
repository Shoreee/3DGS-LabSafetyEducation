using UnityEngine;

// A clear 3:2 window. Its screen, shutter and annotation pass share this
// immutable centre-eye pose. No live third rendering of the splat cloud.
public readonly struct OpticalFinder
{
    public const float Width=.285f, Height=.190f;
    public readonly Pose window;
    public readonly Vector3 eye;
    public readonly float distance;
    public readonly float roll;
    public OpticalFinder(Vector3 eye,Pose window,float roll)
    {
        this.eye=eye;
        this.window=window;
        this.roll=roll;
        distance=Vector3.Distance(window.position,eye);
    }
    public Ray Sight => new Ray(eye,window.position-eye);
    public Matrix4x4 Projection(float near,float far)
    {
        float x=.5f*Width*near/distance, y=.5f*Height*near/distance;
        return Matrix4x4.Frustum(-x,x,-y,y,near,far);
    }
    public Vector3 Local(Vector3 world) => Quaternion.Inverse(window.rotation)*(world-eye);
    public Vector2 UV(Vector3 p) => new Vector2(.5f+p.x*distance/(Width*p.z),.5f+p.y*distance/(Height*p.z));

    // Clip all twelve edges of the annotation box at the lens near plane.
    // Ignoring a vertex behind the eye could lose a partially visible hazard.
    public bool Project(Transform room,WorkshopLevel.Hazard h,float near,float far,out Vector2 location)
    {
        location=default;
        var center=Local(room.TransformPoint(h.center));
        var x=Local(room.TransformPoint(h.center+Vector3.right*h.radii.x))-center;
        var y=Local(room.TransformPoint(h.center+Vector3.up*h.radii.y))-center;
        var z=Local(room.TransformPoint(h.center+Vector3.forward*h.radii.z))-center;
        Vector2 lo=Vector2.positiveInfinity, hi=Vector2.negativeInfinity;
        for(int i=0;i<8;i++)
        {
            var a=center+((i&1)==0?-x:x)+((i&2)==0?-y:y)+((i&4)==0?-z:z);
            if(a.z>=near && a.z<=far) Include(UV(a),ref lo,ref hi);
            for(int k=0;k<3;k++)
            {
                if((i&(1<<k))!=0) continue;
                var b=a+2*(k==0?x:k==1?y:z);
                if((a.z<near)!=(b.z<near)) Include(UV(Vector3.Lerp(a,b,(near-a.z)/(b.z-a.z))),ref lo,ref hi);
                if((a.z>far)!=(b.z>far)) Include(UV(Vector3.Lerp(a,b,(far-a.z)/(b.z-a.z))),ref lo,ref hi);
            }
        }
        lo=Vector2.Max(lo,Vector2.zero); hi=Vector2.Min(hi,Vector2.one);
        if(hi.x<=lo.x || hi.y<=lo.y) return false;
        var p=center.z>near?UV(center):(lo+hi)*.5f;
        if(p.x<0 || p.x>1 || p.y<0 || p.y>1) p=(lo+hi)*.5f;
        location=new Vector2(p.x,1-p.y);
        return true;
    }
    static void Include(Vector2 p,ref Vector2 lo,ref Vector2 hi)
    {
        lo=Vector2.Min(lo,p); hi=Vector2.Max(hi,p);
    }
}

public sealed class FinderPose
{
    // Leave the controller cap below the lower right edge of the photo.
    public static readonly Vector3 Offset=new(-.115f,.144f,.033f);
    Vector3 smooth;
    float roll;
    bool warm;
    public void Reset() => warm=false;
    public bool Read(Transform head,Pose grip,out OpticalFinder finder)
    {
        finder=default;
        // The hand rests under the lower right edge. Roll the camera with the
        // wrist while keeping the window normal pointed towards the viewer.
        var target=grip.position+grip.rotation*Offset;
        var v=target-head.position;
        if(v.magnitude<.24f || v.magnitude>1.18f || Vector3.Dot(head.forward,v.normalized)<.62f)
        {Reset();return false;}
        float dt=Time.unscaledDeltaTime;
        float follow=warm && (target-smooth).sqrMagnitude<.04f ? 1-Mathf.Exp(-dt*42) : 1;
        smooth=Vector3.Lerp(smooth,target,follow);
        Vector3 axis=(smooth-head.position).normalized;
        var up=Vector3.ProjectOnPlane(Vector3.up,axis);
        if(up.sqrMagnitude<.02f) up=Vector3.ProjectOnPlane(head.up,axis);
        var level=Quaternion.LookRotation(axis,up);
        var right=Vector3.ProjectOnPlane(grip.rotation*Vector3.right,axis);
        float angle=right.sqrMagnitude>.12f?Vector3.SignedAngle(level*Vector3.right,right,axis):0;
        float tilt=Mathf.Clamp(angle,-65,65);
        roll=Mathf.LerpAngle(roll,tilt,warm?1-Mathf.Exp(-dt*22):1);
        warm=true;
        finder=new OpticalFinder(head.position,new Pose(smooth,level*Quaternion.AngleAxis(roll,Vector3.forward)),roll);
        return true;
    }
}
