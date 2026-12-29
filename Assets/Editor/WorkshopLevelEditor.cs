using UnityEditor;
using UnityEngine;
using System.Collections.Generic;

[CustomEditor(typeof(WorkshopLevel))]
public sealed class WorkshopLevelEditor : Editor
{
    int hazardIndex, ringIndex;
    int tab;
    WorkshopLevel Level => (WorkshopLevel)target;
    readonly string[] tabs = { "隐患", "行走边界", "比例尺" };

    public override void OnInspectorGUI()
    {
        serializedObject.Update();
        void Field(string key,string label) => EditorGUILayout.PropertyField(serializedObject.FindProperty(key),new GUIContent(label));
        Field("displayName","关卡名称"); Field("metersPerUnit","每个重建单位的米数");
        tab = GUILayout.Toolbar(tab, tabs);
        if (tab == 0)
        {
            Field("hintDelay","提示间隔（秒）");
            if (GUILayout.Button("添加隐患范围"))
            {
                Edit("添加隐患");
                var view = SceneView.lastActiveSceneView;
                Level.hazards.Add(new WorkshopLevel.Hazard { center = Level.transform.InverseTransformPoint(view ? view.pivot : Level.transform.position) });
                hazardIndex = Level.hazards.Count - 1;
            }
            if (Level.hazards.Count>0)
            {
                hazardIndex = EditorGUILayout.IntSlider("当前隐患", hazardIndex, 0, Level.hazards.Count-1);
                serializedObject.ApplyModifiedProperties(); serializedObject.Update();
                var h=serializedObject.FindProperty("hazards").GetArrayElementAtIndex(hazardIndex);
                void HazardField(string key,string label) => EditorGUILayout.PropertyField(h.FindPropertyRelative(key),new GUIContent(label));
                HazardField("title","隐患名称"); HazardField("evidence","照片中应看清的证据");
                HazardField("hint","超时提示"); HazardField("center","中心"); HazardField("radii","三个方向的半径");
                if(GUILayout.Button("移除当前隐患")) {Edit("移除隐患"); Level.hazards.RemoveAt(hazardIndex); hazardIndex=Mathf.Max(0,hazardIndex-1);}
            }
            EditorGUILayout.HelpBox("Shift 点击可见的高斯表面放置当前标记。拖动中心和外侧手柄调整范围。",MessageType.None);
        }
        if (tab == 1)
        {
            if (GUILayout.Button("在视图中心添加轮廓"))
            {
                Edit("添加轮廓");
                var view = SceneView.lastActiveSceneView;
                Vector2 p = Level.transform.InverseTransformPoint(view ? view.pivot : Level.transform.position);
                Level.walkArea.Add(new WorkshopLevel.Ring { points = new List<Vector2> {
                    p + new Vector2(-.5f,-.5f), p + new Vector2(.5f,-.5f), p + new Vector2(.5f,.5f), p + new Vector2(-.5f,.5f) } });
                ringIndex = Level.walkArea.Count-1;
            }
            ringIndex = EditorGUILayout.IntSlider("当前轮廓",ringIndex,0,Mathf.Max(0,Level.walkArea.Count-1));
            EditorGUILayout.HelpBox("拖动顶点。Shift 点击地面在最近的边插入顶点。内部闭合轮廓可圈出设备禁入区。", MessageType.None);
        }
        if (tab == 1 && Level.walkArea.Count>0 && GUILayout.Button("移除当前轮廓"))
        {Edit("移除轮廓"); Level.walkArea.RemoveAt(ringIndex); ringIndex=Mathf.Max(0,ringIndex-1);}
        if (tab == 2) Field("rulerMeters","两点真实距离（米）");
        serializedObject.ApplyModifiedProperties();
        if (tab == 2 && GUILayout.Button("按两点实测距离定尺"))
        {
            float span = Vector3.Distance(Level.rulerStart, Level.rulerEnd);
            if (span > .001f && Level.rulerMeters > 0) { Edit("设置场景比例"); Level.metersPerUnit = Level.rulerMeters / span; }
        }
        if (GUI.changed) SceneView.RepaintAll();
    }

    void Edit(string label)
    {
        Undo.RecordObject(Level, label);
        EditorUtility.SetDirty(Level);
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(Level.gameObject.scene);
    }

    Vector3 Handle(Vector3 p)
    {
        var t = Level.transform;
        EditorGUI.BeginChangeCheck();
        var world = Handles.PositionHandle(t.TransformPoint(p), Quaternion.identity);
        if (!EditorGUI.EndChangeCheck()) return p;
        Edit("移动标记");
        return t.InverseTransformPoint(world);
    }

    void OnSceneGUI()
    {
        var t = Level.transform;
        Handles.color = new Color(.91f, .91f, .92f);
        var click=Event.current;
        if(tab==0 && click.shift && !click.alt && click.button==0 && click.type==EventType.MouseDown)
        {
            if(GaussianSurfacePicker.TryPick(Level,HandleUtility.GUIPointToWorldRay(click.mousePosition),out var surface))
            {
                Edit("拾取高斯表面");
                if(Level.hazards.Count==0) {Level.hazards.Add(new WorkshopLevel.Hazard());hazardIndex=0;}
                Level.hazards[hazardIndex].center=surface; Repaint();
            }
            click.Use();
        }
        if (tab == 0 && hazardIndex < Level.hazards.Count)
        {
            var h = Level.hazards[hazardIndex];
            h.center = Handle(h.center);
            using (new Handles.DrawingScope(t.localToWorldMatrix * Matrix4x4.TRS(h.center, Quaternion.identity, h.radii)))
                foreach (var axis in new[]{Vector3.right,Vector3.up,Vector3.forward}) Handles.DrawWireDisc(Vector3.zero,axis,1);
            var endpoint = Handle(h.center + h.radii) - h.center;
            h.radii = Vector3.Max(Vector3.one*.005f,endpoint);
        }
        if (tab == 2)
        {
            Level.rulerStart = Handle(Level.rulerStart);
            Level.rulerEnd = Handle(Level.rulerEnd);
            Handles.DrawLine(t.TransformPoint(Level.rulerStart), t.TransformPoint(Level.rulerEnd));
        }
        if (tab != 1) return;
        Vector3 World(Vector2 p) => t.TransformPoint(new Vector3(p.x,p.y,LabRoom.FloorModelZ));
        for (int n=0;n<Level.walkArea.Count;n++)
        {
            var points = Level.walkArea[n].points;
            if (points.Count < 1) continue;
            for (int i=0;i<points.Count;i++)
            {
                Handles.DrawLine(World(points[i]),World(points[(i+1)%points.Count]));
                if (n != ringIndex) continue;
                var old = points[i];
                Vector3 next = Handles.FreeMoveHandle(World(old),HandleUtility.GetHandleSize(World(old))*.045f,Vector3.zero,Handles.DotHandleCap);
                if ((next-World(old)).sqrMagnitude > 1e-10f) {Edit("移动边界"); points[i] = t.InverseTransformPoint(next);}
            }
        }
        var e = Event.current;
        if (!e.shift || e.type != EventType.MouseDown || e.button != 0 || ringIndex >= Level.walkArea.Count) return;
        var ray = HandleUtility.GUIPointToWorldRay(e.mousePosition);
        var plane = new Plane(Vector3.up,World(Vector2.zero));
        if (!plane.Raycast(ray,out var hit)) return;
        var ring = Level.walkArea[ringIndex].points;
        var point = ray.GetPoint(hit);
        int edge = 0;
        float best = float.MaxValue;
        for (int i=0;i<ring.Count;i++)
        {
            float d = HandleUtility.DistancePointLine(point,World(ring[i]),World(ring[(i+1)%ring.Count]));
            if (d < best) {best=d; edge=i+1;}
        }
        Edit("插入边界顶点"); ring.Insert(edge,t.InverseTransformPoint(point)); e.Use();
    }
}
