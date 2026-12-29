using System;
using System.Collections.Generic;
using UnityEngine;

public sealed class WorkshopLevel : MonoBehaviour
{
    [Serializable] public class Hazard
    {
        public string title;
        [TextArea] public string evidence;
        public string hint;
        public Vector3 center;
        public Vector3 radii = Vector3.one * .25f;
        public bool IsReady => !string.IsNullOrWhiteSpace(title) && !string.IsNullOrWhiteSpace(evidence)
            && Mathf.Min(radii.x, radii.y, radii.z) > .001f;
    }

    [Serializable] public class Ring { public List<Vector2> points = new(); }

    public string displayName = "工坊一楼";
    [Min(.01f)] public float metersPerUnit = 1.30f;
    public Vector3 rulerStart, rulerEnd = Vector3.right;
    [Min(.001f)] public float rulerMeters = 1;
    [Min(5)] public float hintDelay = 45;
    public List<Hazard> hazards = new();
    public List<Ring> walkArea = new();

    GameObject outline;
    Material outlineMaterial;
    public void ShowBoundary(bool show,Shader shader)
    {
        if (show && !outline && shader)
        {
            outline = new GameObject("可行走区");
            outline.transform.SetParent(transform,false);
            outlineMaterial = new Material(shader);
            outlineMaterial.SetFloat("_Outline",1);
            foreach (var ring in walkArea)
            {
                if (ring.points.Count < 3) continue;
                var child = new GameObject("边界",typeof(LineRenderer));
                child.transform.SetParent(outline.transform,false);
                child.layer=InspectionCamera.MeshLayer;
                var line=child.GetComponent<LineRenderer>();
                line.sharedMaterial=outlineMaterial;
                line.loop=true; line.useWorldSpace=false;
                line.widthMultiplier=.023f; line.numCornerVertices=3;
                line.positionCount=ring.points.Count;
                for(int i=0;i<ring.points.Count;i++)
                    line.SetPosition(i,new Vector3(ring.points[i].x,ring.points[i].y,LabRoom.FloorModelZ+.015f));
            }
        }
        if(outline && outline.activeSelf!=show) outline.SetActive(show);
    }

    void OnDestroy() { if(outlineMaterial) Destroy(outlineMaterial); }

    public bool Walkable(Vector3 world, out Vector3 nearest)
    {
        Vector3 p = transform.InverseTransformPoint(world);
        var point = new Vector2(p.x, p.y);
        var best = point;
        float distance = float.PositiveInfinity;
        bool inside = false;
        foreach (var ring in walkArea)
        {
            var v = ring.points;
            if (v.Count < 3) continue;
            for (int i = 0, j = v.Count - 1; i < v.Count; j = i++)
            {
                var a = v[j];
                var b = v[i];
                if ((a.y > point.y) != (b.y > point.y) &&
                    point.x < a.x + (point.y - a.y) * (b.x - a.x) / (b.y - a.y)) inside = !inside;
                var edge = b - a;
                var q = a + edge * Mathf.Clamp01(Vector2.Dot(point - a, edge) / Mathf.Max(.000001f, edge.sqrMagnitude));
                float d = (point - q).sqrMagnitude;
                if (d < distance) { distance = d; best = q; }
            }
        }
        nearest = transform.TransformPoint(new Vector3(best.x, best.y, p.z));
        return inside || distance < 1e-8f;
    }

    public Hazard Aim(Ray sight)
    {
        // A center ray through the inner ellipsoid is stronger evidence than a
        // screen-space rectangle whose corner merely overlaps the photograph.
        var origin = transform.InverseTransformPoint(sight.origin);
        var ray = transform.worldToLocalMatrix.MultiplyVector(sight.direction);
        Hazard closest = null;
        float first = float.PositiveInfinity;
        foreach (var h in hazards)
        {
            if (!h.IsReady) continue;
            var inv = new Vector3(1/h.radii.x, 1/h.radii.y, 1/h.radii.z) / .86f;
            var o = Vector3.Scale(origin - h.center, inv);
            var d = Vector3.Scale(ray, inv);
            float a = Vector3.Dot(d, d), b = Vector3.Dot(o, d), c = Vector3.Dot(o, o) - 1;
            float delta = b*b - a*c;
            if (delta < 0 || c <= 0 || a < 1e-8f) continue;
            float hit = (-b - Mathf.Sqrt(delta)) / a;
            if (hit < .08f || hit >= first) continue;
            closest = h;
            first = hit;
        }
        return closest;
    }
}
