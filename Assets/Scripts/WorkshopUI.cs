using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

// All sheets, buttons and glyphs use the built-in stereo-compatible UI material.
// Rounded nine-slices share one atlas; there is no per-eye blur or GrabPass.
public sealed class WorkshopUI
{
    public static readonly Color Ink=new Color32(32,32,33,255), Soft=new Color32(85,85,87,255),
        White=Color.white, Frost=new Color32(247,247,248,227), Silver=new Color32(180,180,183,255),
        Steel=new Color32(96,96,100,255),
        Shade=new Color(0,0,0,.20f);
    public static Color Alpha(Color c,float a) {c.a=a;return c;}
    public static float Ease(float t) => 1-Mathf.Pow(1-Mathf.Clamp01(t),3);
    public static float Damp(float rate) => 1-Mathf.Exp(-rate*Time.unscaledDeltaTime);
    readonly Font font;
    readonly Texture2D atlas;
    readonly Sprite rounded,ring,haze,alloy;
    readonly List<Sprite> symbols=new();
    public enum Mark {Camera,Hint,Grid,Check,Right,Mic,Level,Pin,Exit}
    public WorkshopUI(Font font)
    {
        this.font=font;
        const int size=128;
        atlas=new Texture2D(size*4,size*4,TextureFormat.RGBA32,true);
        atlas.name="工坊 · 界面图集"; atlas.wrapMode=TextureWrapMode.Clamp;
        atlas.filterMode=FilterMode.Trilinear; atlas.anisoLevel=4;
        var pixels=new Color32[size*size*16];
        Sprite Stamp(int index,System.Func<Vector2,float> coverage,float edge=0)
        {
            int cx=(index%4)*size,cy=(index/4)*size;
            for(int y=0;y<size;y++) for(int x=0;x<size;x++)
            {
                float a=coverage(new Vector2(x-63.5f,y-63.5f));
                // A narrow silver edge and broad satin highlight. All RGB channels
                // are identical, so the selected surface stays neutral.
                byte tone=255;
                if(index==12)
                {
                    float f=(x*.23f+y*.77f)/128;
                    float light=Mathf.Exp(-Mathf.Pow((f-.67f)*6.1f,2));
                    tone=(byte)(158+49*f+55*light);
                }
                pixels[(cy+y)*size*4+cx+x]=new Color32(tone,tone,tone,(byte)(Mathf.Clamp01(a)*255));
            }
            return Sprite.Create(atlas,new Rect(cx+2,cy+2,124,124),Vector2.one*.5f,100,0,SpriteMeshType.FullRect,Vector4.one*edge);
        }
        rounded=Stamp(0,p=>Round(p,60,60,55),58);
        ring=Stamp(1,p=>3.8f-Mathf.Abs(p.magnitude-55));
        haze=Stamp(2,p=>Mathf.SmoothStep(0,1,(60-p.magnitude)/30),61);
        for(int i=0;i<= (int)Mark.Exit;i++) symbols.Add(Stamp(3+i,p=>Glyph((Mark)i,p)));
        alloy=Stamp(12,p=>Round(p,60,60,56),59);
        atlas.SetPixels32(pixels);atlas.Apply(true,true);
    }
    public void Dispose()
    {
        foreach(var s in symbols) Object.Destroy(s);
        Object.Destroy(alloy);Object.Destroy(rounded);Object.Destroy(ring);Object.Destroy(haze);Object.Destroy(atlas);
    }
    static float Round(Vector2 p,float x,float y,float r)
    {
        var d=new Vector2(Mathf.Abs(p.x)-x+r,Mathf.Abs(p.y)-y+r);
        return r+.5f-Vector2.Max(d,Vector2.zero).magnitude-Mathf.Min(Mathf.Max(d.x,d.y),0);
    }
    static float Glyph(Mark mark,Vector2 p)
    {
        float ink=0;
        void Stroke(float x,float y,float u,float v,float r=4)
        {
            var d=new Vector2(u-x,v-y); var a=p-new Vector2(x,y);
            ink=Mathf.Max(ink,r+.5f-(a-d*Mathf.Clamp01(Vector2.Dot(a,d)/d.sqrMagnitude)).magnitude);
        }
        void Circle(float x,float y,float radius,float r=4)
        {ink=Mathf.Max(ink,r+.5f-Mathf.Abs((p-new Vector2(x,y)).magnitude-radius));}
        switch(mark)
        {
            case Mark.Camera:
                var q=p+new Vector2(0,6);
                ink=4.5f-Mathf.Abs(Round(q,47,33,10));
                Circle(0,-6,18);Stroke(-22,28,-15,40);Stroke(-15,40,15,40);Stroke(15,40,22,28);break;
            case Mark.Grid:
                ink=4-Mathf.Abs(Round(p,44,43,9));
                for(int i=-1;i<=1;i+=2){Stroke(i*15,-42,i*15,42,3);Stroke(-42,i*14,42,i*14,3);}
                break;
            case Mark.Hint:
                if(p.y>=-9) Circle(0,12,32);
                for(int i=-1;i<=1;i+=2)Stroke(i*25,-8,i*14,-25);
                Stroke(-14,-25,14,-25);Stroke(-9,-41,9,-41);break;
            case Mark.Check:Stroke(-41,0,-12,-27,6);Stroke(-12,-27,40,30,6);break;
            case Mark.Right:Stroke(-15,33,18,0,5);Stroke(18,0,-15,-33,5);break;
            case Mark.Mic:
                ink=4-Mathf.Abs(Round(p-new Vector2(0,16),16,31,16));
                if(p.y<=0)Circle(0,0,32);Stroke(0,-33,0,-45);Stroke(-14,-45,14,-45);break;
            case Mark.Level:
                Circle(0,0,32);Circle(0,0,6);Stroke(-48,0,-23,0);Stroke(23,0,48,0);
                Stroke(0,-48,0,-23);Stroke(0,23,0,48);break;
            case Mark.Pin:
                if(p.y>=-5)Circle(0,12,33);Circle(0,12,10);Stroke(-28,-5,0,-44);Stroke(28,-5,0,-44);break;
            case Mark.Exit:
                Stroke(-5,40,-36,40);Stroke(-36,40,-36,-40);Stroke(-36,-40,-5,-40);
                Stroke(-8,0,44,0);Stroke(22,22,44,0);Stroke(22,-22,44,0);break;
        }
        return ink;
    }
    public static RectTransform Node(Transform parent,string label,float x=0,float y=0,float w=0,float h=0)
    {
        var go=new GameObject(label,typeof(RectTransform));go.layer=InspectionCamera.HudLayer;
        var r=(RectTransform)go.transform;r.SetParent(parent,false);r.anchoredPosition=new Vector2(x,y);
        r.sizeDelta=new Vector2(w,h);return r;
    }
    public static RectTransform Surface(Transform parent,Camera camera,string label,float scale,int order)
    {
        var root=Node(parent,label,0,0,1080,720);
        var cv=root.gameObject.AddComponent<Canvas>();cv.renderMode=RenderMode.WorldSpace;
        cv.worldCamera=camera;cv.sortingOrder=order;root.localScale=Vector3.one*scale;
        return root;
    }
    public static CanvasGroup Group(Transform parent,string label,float x=0,float y=0)
    {
        var g=Node(parent,label,x,y).gameObject.AddComponent<CanvasGroup>();
        g.blocksRaycasts=false; g.interactable=false;g.alpha=0;return g;
    }
    public Image Box(Transform parent,float x,float y,float w,float h,float radius,Color c,string name="底色",bool shadow=false)
    {
        var r=Node(parent,name,x,y,w,h);
        var img=r.gameObject.AddComponent<Image>(); img.color=c;img.raycastTarget=false;
        if(radius>0)
        {
            img.sprite=shadow?haze:rounded;img.type=Image.Type.Sliced;
            img.pixelsPerUnitMultiplier=58/Mathf.Min(radius,.5f*Mathf.Min(w,h));
        }
        return img;
    }
    public Image Satin(Transform parent,float x,float y,float size)
    {
        var img=Box(parent,x,y,size,size,size*.5f,White,"哑光银");
        img.sprite=alloy;
        return img;
    }
    public Image Sheet(Transform parent,float x,float y,float w,float h,float radius,Color? tint=null)
    {
        Box(parent,x,y-5,w+20,h+22,radius+12,Shade,"投影",true);
        Box(parent,x,y,w+2,h+2,radius+1,Alpha(White,.62f),"边光");
        return Box(parent,x,y,w,h,radius,tint??Frost,"浮层");
    }
    public Image Icon(Transform parent,Mark mark,float x,float y,float size,Color c)
    {
        var img=Box(parent,x,y,size,size,0,c,mark.ToString());
        img.sprite=symbols[(int)mark];return img;
    }
    public Image Ring(Transform parent,float x,float y,float size,Color c,float fraction=1)
    {
        var img=Box(parent,x,y,size,size,0,c,"进度");
        img.sprite=ring;img.type=Image.Type.Filled;img.fillMethod=Image.FillMethod.Radial360;
        img.fillOrigin=(int)Image.Origin360.Top;img.fillAmount=fraction;return img;
    }
    public Text Label(Transform parent,string title,float x,float y,int px,float w,Color c,TextAnchor align=TextAnchor.MiddleCenter,bool bold=false)
    {
        var t=Node(parent,"文字",x,y,w,px*1.7f).gameObject.AddComponent<Text>();
        t.font=font;t.fontSize=px;t.alignment=align;t.color=c;t.raycastTarget=false;t.supportRichText=false;
        t.horizontalOverflow=HorizontalWrapMode.Overflow;t.verticalOverflow=VerticalWrapMode.Overflow;
        t.fontStyle=bold?FontStyle.Bold:FontStyle.Normal;t.text=title;
        return t;
    }
    public void Key(Transform parent,string key,float x,float y,float size=38)
    {
        Box(parent,x,y,size,size,size/2,Ink);
        Label(parent,key,x,y+1,Mathf.RoundToInt(size*.55f),size,White,TextAnchor.MiddleCenter,true);
    }
}
