using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using Gaussians.ThreeD;

public static class OriginalModelAssets {
    public const string Folder = "Assets/Model/SpatialFP32";
    [Serializable] class Manifest {public int count,clusterSize;public Part[] parts;}
    [Serializable] class Part {public int index,count;public float[] boundsMin,boundsMax,renderMin,renderMax;public string attributesSHA256,shSHA256;}
    static Vector3 V(float[] a)=>new(a[0],a[1],a[2]);
    public static GaussianSplat3DAsset[] Load(){
        const string folder=Folder;
        var manifest=JsonUtility.FromJson<Manifest>(File.ReadAllText(folder+"/manifest.json"));
        if(manifest.count!=3492528 || manifest.clusterSize!=256)throw new Exception("Original Gaussian count mismatch");
        var result=new GaussianSplat3DAsset[manifest.parts.Length];int total=0;
        foreach(var part in manifest.parts){
            string prefix=$"{folder}/Lab-{part.index:D2}";
            AssetDatabase.ImportAsset(prefix+"-attributes.bytes",ImportAssetOptions.ForceSynchronousImport);
            AssetDatabase.ImportAsset(prefix+"-sh.bytes",ImportAssetOptions.ForceSynchronousImport);
            var attributes=AssetDatabase.LoadAssetAtPath<TextAsset>(prefix+"-attributes.bytes");
            var sh=AssetDatabase.LoadAssetAtPath<TextAsset>(prefix+"-sh.bytes");
            if(attributes.GetData<byte>().Length!=(long)part.count*48 || sh.GetData<byte>().Length!=(long)part.count*192)throw new Exception("FP32 data size mismatch");
            var asset=AssetDatabase.LoadAssetAtPath<GaussianSplat3DAsset>(prefix+".asset");
            if(!asset){asset=ScriptableObject.CreateInstance<GaussianSplat3DAsset>();AssetDatabase.CreateAsset(asset,prefix+".asset");}
            var bounds=new Bounds((V(part.boundsMin)+V(part.boundsMax))*.5f,V(part.boundsMax)-V(part.boundsMin));
            asset.InitializeFloat(part.count,3,attributes,sh,bounds,Hash128.Compute(part.attributesSHA256+part.shSHA256));
            asset.SetRenderBounds(V(part.renderMin),V(part.renderMax));
            if(!asset.hasValidFloatData)throw new Exception("Invalid FP32 Gaussian data");
            EditorUtility.SetDirty(asset);result[part.index]=asset;total+=part.count;
        }
        if(total!=3492528)throw new Exception("Original parts incomplete");
        AssetDatabase.SaveAssets();return result;
    }
}
