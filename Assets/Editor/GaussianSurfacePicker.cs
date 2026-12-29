using System.Collections.Generic;
using Gaussians.ThreeD;
using UnityEngine;

// Runs only on an author's click. Accumulate opacity front to back so a
// stray foreground Gaussian does not move the marker off the visible surface.
static class GaussianSurfacePicker
{
    struct Hit { public float depth, opacity; }
    public static bool TryPick(WorkshopLevel level,Ray world,out Vector3 position)
    {
        position=default;
        var hits=new List<Hit>();
        foreach(var bank in level.GetComponentsInChildren<GaussianSplat3DRenderer>())
        {
            var asset=bank.m_Asset;
            if(!asset || !asset.hasValidFloatData || !bank.m_SpatialClusterBounds) continue;
            var matrix=bank.transform.worldToLocalMatrix;
            Vector3 origin=matrix.MultiplyPoint3x4(world.origin);
            Vector3 direction=matrix.MultiplyVector(world.direction);
            var ray=new Ray(origin,direction);
            var bounds=bank.m_SpatialClusterBounds.GetData<Vector4>();
            var data=asset.floatSplats.GetData<Vector4>();
            for(int k=0;k+1<bounds.Length;k+=2)
            {
                var min=bounds[k];
                var box=new Bounds();
                box.SetMinMax((Vector3)min-Vector3.one*(3.5f*min.w),(Vector3)bounds[k+1]+Vector3.one*(3.5f*min.w));
                if(!box.IntersectRay(ray)) continue;
                int first=(k/2)*256;
                int end=Mathf.Min(first+256,data.Length/3);
                for(int i=first;i<end;i++)
                {
                    var attr=data[i*3];
                    if(attr.w<.004f) continue;
                    var scale=data[i*3+1];
                    var rot=data[i*3+2];
                    var inv=Quaternion.Inverse(new Quaternion(rot.x,rot.y,rot.z,rot.w));
                    var axes=new Vector3(1/Mathf.Max(scale.x,.00001f),1/Mathf.Max(scale.y,.00001f),1/Mathf.Max(scale.z,.00001f));
                    var o=Vector3.Scale(inv*(origin-(Vector3)attr),axes);
                    var d=Vector3.Scale(inv*direction,axes);
                    float t=-Vector3.Dot(o,d)/Mathf.Max(d.sqrMagnitude,1e-12f);
                    if(t<.03f || t>150) continue;
                    float density=(o+d*t).sqrMagnitude;
                    if(density>12) continue;
                    hits.Add(new Hit{depth=t,opacity=Mathf.Clamp01(attr.w*Mathf.Exp(-.5f*density))});
                }
            }
        }
        hits.Sort((a,b)=>a.depth.CompareTo(b.depth));
        float transmittance=1;
        foreach(var hit in hits)
        {
            transmittance*=1-hit.opacity;
            if(transmittance>.5f) continue;
            position=level.transform.InverseTransformPoint(world.GetPoint(hit.depth));
            return true;
        }
        return false;
    }
}
