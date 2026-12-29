using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;

public sealed class WorkshopMesh : MonoBehaviour
{
    readonly List<XRMeshSubsystem> providers=new();
    readonly List<MeshInfo> changes=new();
    readonly Queue<MeshId> work=new();
    readonly HashSet<MeshId> queued=new();
    readonly Dictionary<MeshId,MeshFilter> meshes=new();
    Transform meshRoot;
    Material scan;
    XRMeshSubsystem provider;
    bool ownStart, generating, acquiring=true;
    float nextRead;
    public void Setup(Transform origin,Shader shader)
    {
        meshRoot=new GameObject("现实扫描网格").transform;
        meshRoot.SetParent(origin,false);
        meshRoot.gameObject.SetActive(false);
        if(shader) scan=new Material(shader);
    }
    public void Acquire(bool on) {acquiring=on;}
    public void Scan(Vector3 center,float radius)
    {
        if(!scan) return;
        acquiring=true;
        meshRoot.gameObject.SetActive(true);
        scan.SetVector("_Wave",new Vector4(center.x,center.y,center.z,radius));
    }
    public void Hide() {meshRoot.gameObject.SetActive(false);}
    void Update()
    {
        if(!acquiring || !scan) return;
        if(Time.unscaledTime>=nextRead)
        {
            nextRead=Time.unscaledTime+.5f;
            if(provider==null)
            {
                SubsystemManager.GetSubsystems(providers);
                if(providers.Count==0) return;
                provider=providers[0];
                if(!provider.running) {provider.Start();ownStart=true;}
            }
            changes.Clear();
            if(provider.running && provider.TryGetMeshInfos(changes))
            {
                foreach(var item in changes)
                {
                    if(item.ChangeState==MeshChangeState.Removed)
                    {
                        queued.Remove(item.MeshId);
                        if(meshes.TryGetValue(item.MeshId,out var old))
                        {Destroy(old.sharedMesh);Destroy(old.gameObject);meshes.Remove(item.MeshId);}
                    }
                    else if((item.ChangeState==MeshChangeState.Added || item.ChangeState==MeshChangeState.Updated)
                        && queued.Add(item.MeshId)) work.Enqueue(item.MeshId);
                }
            }
        }
        if(generating || work.Count==0 || provider==null || !provider.running) return;
        var id=work.Dequeue();
        if(!queued.Remove(id)) return;
        if(!meshes.TryGetValue(id,out var mf))
        {
            var go=new GameObject("扫描表面",typeof(MeshFilter),typeof(MeshRenderer));
            go.layer=InspectionCamera.MeshLayer;
            go.transform.SetParent(meshRoot,false);
            go.GetComponent<MeshRenderer>().sharedMaterial=scan;
            mf=go.GetComponent<MeshFilter>();
            mf.sharedMesh=new Mesh(); meshes.Add(id,mf);
        }
        generating=true;
        provider.GenerateMeshAsync(id,mf.sharedMesh,null,MeshVertexAttributes.None,result=>
        {
            generating=false;
            if(this && mf) mf.gameObject.SetActive(result.Status==MeshGenerationStatus.Success);
        });
    }
    void OnDestroy()
    {
        if(ownStart && provider!=null && provider.running) provider.Stop();
        foreach(var mf in meshes.Values) if(mf) Destroy(mf.sharedMesh);
        if(scan) Destroy(scan);
    }
}
