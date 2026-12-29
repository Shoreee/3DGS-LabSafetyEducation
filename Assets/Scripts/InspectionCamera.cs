using System;
using Process = System.Diagnostics.Process;
using ProcessStartInfo = System.Diagnostics.ProcessStartInfo;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using UnityEngine.Experimental.Rendering;
using Gaussians.ThreeD;
using UnityEngine;
using System.Threading;

public sealed partial class InspectionCamera : MonoBehaviour
{
    public const int HudLayer = 5, MeshLayer = 30;
    Camera lens;
    AudioClip clip;
    string mic;
    public bool Recording => clip;
    public bool Busy { get; private set; }
    public string LastPhoto { get; private set; }

    // Read back once in Unity's bottom-left pixel order. Hand the original
    // texture to the print and move encoding + storage off the XR thread.
    public Texture2D Capture(Camera head, OpticalFinder finder,out Task<byte[]> encoded)
    {
        if (!lens)
        {
            var go = new GameObject("取景相机");
            go.transform.SetParent(transform, false);
            lens = go.AddComponent<Camera>();
            var settings = go.AddComponent<GaussianSplat3DBuiltinSettings>();
            settings.m_OpaqueSourceColorResolve = true;
            settings.m_HideWorkshopFlow = true;
        }
        lens.CopyFrom(head);
        lens.enabled = false;
        lens.stereoTargetEye = StereoTargetEyeMask.None;
        lens.cullingMask &= ~((1 << HudLayer) | (1 << MeshLayer));
        lens.transform.SetPositionAndRotation(finder.eye,finder.window.rotation);
        lens.ResetWorldToCameraMatrix();
        lens.rect = new Rect(0,0,1,1);
        lens.aspect = OpticalFinder.Width / OpticalFinder.Height;
        lens.projectionMatrix = finder.Projection(head.nearClipPlane,head.farClipPlane);
        lens.ResetCullingMatrix();
        lens.clearFlags = CameraClearFlags.SolidColor;
        lens.backgroundColor = new Color(.032f,.032f,.032f,1);
        var previous = RenderTexture.active;
        var target = RenderTexture.GetTemporary(1536,1024,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
        Texture2D photo = null;
        try
        {
            lens.targetTexture = target;
            lens.Render();
            RenderTexture.active = target;
            photo = new Texture2D(target.width,target.height,TextureFormat.RGBA32,false);
            photo.ReadPixels(new Rect(0,0,target.width,target.height),0,0,false);
            byte[] pixels=photo.GetRawTextureData();
            photo.Apply(false,true);
            string directory=Path.Combine(Application.persistentDataPath,"Photos");
            string path=Path.Combine(directory,DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+".jpg");
            LastPhoto=path;
            encoded=Task.Run(()=>
            {
                var bytes=ImageConversion.EncodeArrayToJPG(pixels,GraphicsFormat.R8G8B8A8_UNorm,1536,1024,0,94);
                if(bytes==null || bytes.Length==0) throw new IOException("照片编码失败");
                Directory.CreateDirectory(directory);
                File.WriteAllBytes(path,bytes);
                return bytes;
            });
            var preview=photo;
            photo=null; // ownership transfers to InspectionHud
            return preview;
        }
        finally
        {
            if (photo) Destroy(photo);
            lens.targetTexture = null;
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(target);
        }
    }

    // Whisper on the streaming PC transcribes successive, growing snapshots.
    // At most one provisional decode is active per take. A late callback cannot
    // replace either a newer take or the exact text that the player confirmed.
    readonly float[] meter=new float[512];
    float inputLevel;
    int nextSample,lastSample;
    CancellationTokenSource stop;
    Task<Words> decoding;
    public string Transcript { get; private set; }
    public string VoiceError { get; private set; }
    public bool Finalizing { get; private set; }
    public float InputLevel => inputLevel;
    public bool Confirmable => !Recording && !Finalizing && string.IsNullOrEmpty(VoiceError) && !string.IsNullOrWhiteSpace(Transcript);
    readonly struct Words
    {
        public readonly string text,error;
        public Words(string text,string error=null){this.text=text;this.error=error;}
    }
    public void StartVoice()
    {
        CancelVoice();ResetVerdict();
        Transcript=VoiceError="";
        try
        {
            var devices=Microphone.devices;
            if(devices.Length==0){VoiceError="没有找到麦克风";return;}
            mic=Array.Find(devices,n=>n.IndexOf("PicoStreamingMicrophone",StringComparison.OrdinalIgnoreCase)>=0)
                ?? Array.Find(devices,n=>n.IndexOf("PICO",StringComparison.OrdinalIgnoreCase)>=0);
            clip=Microphone.Start(mic,false,16,16000);
            if(!clip){VoiceError="无法打开麦克风";return;}
            nextSample=(int)(clip.frequency*.85f);lastSample=0;
        }
        catch(Exception){VoiceError="无法打开麦克风";CloseMic();}
    }
    void CloseMic()
    {
        if(!clip)return;
        try {Microphone.End(mic);}catch(Exception){}
        Destroy(clip);clip=null;
    }
    void StopDecoder()
    {
        stop?.Cancel();stop?.Dispose();stop=null;decoding=null;
    }
    void CancelVoice()
    {
        StopDecoder();CloseMic();
        Finalizing=false;inputLevel=0;
    }
    public void UpdateVoice(bool finish)
    {
        if(decoding!=null && decoding.IsCompleted)
        {
            var result=decoding.Status==TaskStatus.RanToCompletion?decoding.Result:new Words("","本机转写中断");
            bool final=Finalizing;
            StopDecoder();Finalizing=false;
            if(!string.IsNullOrEmpty(result.error))
            {
                // A temporary preview failure must not cut off the microphone.
                // The final full take still runs with the conservative CLI flags.
                if(!final && result.error!="本机缺少语音模型") nextSample=int.MaxValue;
                else {VoiceError=result.error;CloseMic();return;}
            }
            if(!string.IsNullOrWhiteSpace(result.text))Transcript=result.text;
            else if(final) {Transcript="";VoiceError="没有听清，请再说一次";}
        }
        if(!clip)return;
        try
        {
            int count=Mathf.Clamp(Microphone.GetPosition(mic),0,clip.samples);
            lastSample=Mathf.Max(lastSample,count);
            if(count>meter.Length && clip.GetData(meter,count-meter.Length))
            {
                float sum=0;foreach(float v in meter)sum+=v*v;
                float amplitude=Mathf.Clamp01(Mathf.Sqrt(sum/meter.Length)*16);
                inputLevel=Mathf.Lerp(inputLevel,amplitude,1-Mathf.Exp(-Time.unscaledDeltaTime*22));
            }
            if(!finish && (decoding!=null || count<nextSample))return;
            if(finish){StopDecoder();count=lastSample;}
            nextSample=count+(int)(.9f*clip.frequency);
            if(count<clip.frequency*.35f)
            {
                if(finish){CloseMic();VoiceError="录音太短，请再说一次";}
                return;
            }
            int channels=clip.channels, frequency=clip.frequency;
            var samples=new float[count*channels];
            if(!clip.GetData(samples,0))
            {
                if(!finish)return;
                throw new IOException();
            }
            if(finish)CloseMic();
            Finalizing=finish;
            string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"JewelleryLab","Whisper");
            string take=Path.Combine(Application.temporaryCachePath,"inspection-"+Guid.NewGuid().ToString("N"));
            stop=new CancellationTokenSource();
            var token=stop.Token;
            decoding=Task.Run(()=>DecodeAudio(samples,channels,frequency,folder,take,finish,token));
        }
        catch(Exception) {CancelVoice();VoiceError="录音中断，请再说一次";}
    }
    static Words DecodeAudio(float[] samples,int channels,int hz,string folder,string take,bool final,CancellationToken token)
    {
        string executable=Path.Combine(folder,"whisper-cli.exe"),model=Path.Combine(folder,"ggml-small-q5_1.bin");
        if(!File.Exists(executable)||!File.Exists(model))return new Words("","本机缺少语音模型");
        try
        {
            float peak=0;
            foreach(var v in samples)peak=Math.Max(peak,Math.Abs(v));
            if(peak<.001f || token.IsCancellationRequested)return new Words("");
            // Some local builds reject sub-second speech. Pad the snapshot,
            // without changing the microphone clock or delaying the shutter.
            int minimum=(int)(1.10f*hz)*channels;
            if(samples.Length<minimum)Array.Resize(ref samples,minimum);
            using(var w=new BinaryWriter(File.Create(take+".wav")))
            {
                void Tag(string tag)=>w.Write(Encoding.ASCII.GetBytes(tag));
                int size=samples.Length*2;
                Tag("RIFF");w.Write(36+size);Tag("WAVE");Tag("fmt ");w.Write(16);
                w.Write((short)1);w.Write((short)channels);w.Write(hz);
                w.Write(hz*channels*2);w.Write((short)(channels*2));w.Write((short)16);
                Tag("data");w.Write(size);
                foreach(float v in samples)w.Write((short)(Math.Min(1,Math.Max(-1,v))*32767));
            }
            if(token.IsCancellationRequested)return new Words("");
            using var worker=Process.Start(new ProcessStartInfo
            {
                FileName=executable,WorkingDirectory=folder,
                Arguments=$"-m \"{model}\" -f \"{take}.wav\" -of \"{take}\" -otxt -l zh -ng -nt -t 4"+(final?"":" -bs 1 -bo 1"),
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,RedirectStandardOutput=true
            });
            worker.BeginErrorReadLine();worker.BeginOutputReadLine();
            var timer=System.Diagnostics.Stopwatch.StartNew();
            while(!worker.WaitForExit(60))
            {
                if(!token.IsCancellationRequested && timer.Elapsed.TotalSeconds<35)continue;
                try {worker.Kill();worker.WaitForExit(1000);}catch(InvalidOperationException){}
                return new Words("","转写超时，请再说一次");
            }
            if(worker.ExitCode!=0 || !File.Exists(take+".txt"))return new Words("","本机转写失败，请重试");
            string text=File.ReadAllText(take+".txt").Replace("\r","").Replace("\n","").Trim();
            return new Words(text);
        }
        catch(Exception){return new Words("","无法启动本机语音识别");}
        finally
        {
            try {File.Delete(take+".wav");File.Delete(take+".txt");}
            catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
    public void Cancel(){CancelReviewRequest();CancelVoice();}
    void OnDisable()=>Cancel();
}
