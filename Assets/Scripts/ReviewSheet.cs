using UnityEngine;
using UnityEngine.UI;
using static WorkshopUI;

public enum SheetMode { Listening, Finishing, Check, MicError, Streaming, Retry, Found, Duplicate }

// Photo, quoted statement and the review are separate layers. The primary
// affordance always describes the next action, never a simulated percentage.
public sealed class ReviewSheet
{
    readonly RectTransform paper,body;
    readonly CanvasGroup quote,upper;
    readonly Text heading,statement,spoken,primary,pageTag,secondary;
    readonly Image spinner,check;
    readonly RawImage print;
    readonly GameObject again,confirm;
    readonly Image[] wave=new Image[7];
    SheetMode mode;
    string text="",observation="",lastText="";
    int page,visible,cachedStart=-1;
    string cachedWords;
    bool scrollReady=true;
    float response,fold,reveal,began;
    const int Line=22,Page=2*Line;
    public ReviewSheet(WorkshopUI ui,Transform root)
    {
        upper=Group(root,"照片与原话",0,69);
        paper=Node(upper.transform,"相纸");
        ui.Sheet(paper,0,0,464,334,23,new Color(.988f,.988f,.988f));
        print=Node(paper,"已拍照片",0,7,432,288).gameObject.AddComponent<RawImage>();
        print.raycastTarget=false;
        quote=Group(upper.transform,"你的说明",171,0);
        ui.Sheet(quote.transform,0,0,390,218,27);
        ui.Label(quote.transform,"你的说明",0,71,21,326,Soft,TextAnchor.MiddleLeft);
        spoken=ui.Label(quote.transform,"",0,-16,23,326,Ink,TextAnchor.MiddleLeft);
        spoken.rectTransform.sizeDelta=new Vector2(326,142);
        spoken.horizontalOverflow=HorizontalWrapMode.Wrap;
        spoken.verticalOverflow=VerticalWrapMode.Truncate;
        body=Node(root,"字幕与反馈",0,-257);
        ui.Sheet(body,0,0,732,262,41);
        heading=ui.Label(body,"",44,83,24,540,Ink,TextAnchor.MiddleLeft,true);
        pageTag=ui.Label(body,"",215,83,21,206,Soft,TextAnchor.MiddleRight);
        statement=ui.Label(body,"",0,10,27,644,Ink,TextAnchor.MiddleLeft);
        statement.rectTransform.sizeDelta=new Vector2(644,95);
        spinner=ui.Ring(body,-287,83,42,Steel,.7f);
        check=ui.Icon(body,Mark.Check,-287,83,36,Ink);
        for(int i=0;i<wave.Length;i++)wave[i]=ui.Box(body,-314+9*i,83,5,34,2.5f,Steel);
        ui.Box(body,0,-47,644,1.7f,0,Alpha(Ink,.14f));
        again=Node(body,"重说",0,-87).gameObject;
        ui.Box(again.transform,-40,0,79,39,20,Alpha(Silver,.40f));
        ui.Label(again.transform,"握把",-40,0,21,78,Ink);
        ui.Label(again.transform,"重说",46,0,23,73,Ink);
        confirm=Node(body,"确认",-224,-87).gameObject;
        ui.Key(confirm.transform,"A",-70,0,40);
        primary=ui.Label(confirm.transform,"",20,0,24,130,Ink);
        ui.Key(body,"B",187,-87,39);
        secondary=ui.Label(body,"重拍",264,-87,24,95,Ink);
    }
    public void SetPhoto(Texture image)
    {
        print.texture=image;response=fold=upper.alpha=0;
        ResetTake();
    }
    public void ResetTake()
    {
        mode=SheetMode.Listening;page=visible=0;cachedStart=-1;reveal=0;
        lastText=text=observation=spoken.text=statement.text=pageTag.text="";
        began=Time.unscaledTime;
    }
    public void Present(SheetMode state,string words,string detail,float volume,float axis=0)
    {
        if(mode!=state){began=Time.unscaledTime;mode=state;}
        bool live=mode==SheetMode.Listening, streaming=mode==SheetMode.Streaming;
        bool complete=mode==SheetMode.Found || mode==SheetMode.Duplicate;
        bool waiting=mode==SheetMode.Finishing || streaming;
        bool reviewing=streaming || complete || mode==SheetMode.Retry;
        heading.text=mode switch
        {
            SheetMode.Listening=>"正在听",
            SheetMode.Finishing=>"正在校对",
            SheetMode.Check=>"确认你的说明",
            SheetMode.MicError=>"录音未完成",
            SheetMode.Streaming=>"DeepSeek 正在核对",
            SheetMode.Found=>"已找到",
            SheetMode.Duplicate=>"已记录过",
            _=>"暂未通过"
        };
        primary.text=live?"说完了":mode==SheetMode.Check?"提交":complete?"继续":mode==SheetMode.Retry?"再提交":"重说";
        confirm.SetActive(!waiting);
        again.SetActive(!complete && state!=SheetMode.MicError);
        secondary.text=streaming?"取消":complete?"取景":"重拍";
        check.enabled=complete||state==SheetMode.Check;
        spinner.enabled=waiting;
        for(int i=0;i<wave.Length;i++)
        {
            wave[i].enabled=live;
            float motion=.35f+.65f*Mathf.Abs(Mathf.Sin(i*1.27f+Time.unscaledTime*10));
            wave[i].transform.localScale=new Vector3(1,.15f+motion*volume,1);
        }
        heading.rectTransform.anchoredPosition=new Vector2(live||check.enabled||waiting?44:-52,83);
        if(reviewing)
        {
            if(words!=text)
            {
                text=words??"";
                spoken.text=text.Length<=36?text:text.Substring(0,35)+"…";
            }
            // The network controls the available prefix. Interpolate only
            // received characters when a proxy coalesces several SSE frames.
            observation=detail??"";
            if(!streaming || observation.Length==0)visible=observation.Length;
            visible=Mathf.Min(visible,observation.Length);
            pageTag.text="";
            if(visible>0 || !streaming)statement.text=Lines(observation.Substring(0,visible),0);
        }
        else
        {
            bool error=state==SheetMode.MicError;
            string msg=error?detail:words;
            if(string.IsNullOrEmpty(msg)) msg=live?"请说出照片里的安全问题":"正在整理最后一句";
            int pages=Mathf.Max(1,(msg.Length+Page-1)/Page);
            if(msg!=lastText) {page=pages-1;lastText=msg;}
            if(Mathf.Abs(axis)<.3f)scrollReady=true;
            if(!live && scrollReady && Mathf.Abs(axis)>.65f)
            {page=Mathf.Clamp(page+(axis>0?-1:1),0,pages-1);scrollReady=false;}
            int start=live?Mathf.Max(0,msg.Length-Page):page*Page;
            if(cachedWords!=msg || cachedStart!=start)
            {statement.text=Lines(msg,start);cachedStart=start;cachedWords=msg;}
            pageTag.text=pages<=1?"":live?$"{pages} / {pages}":$"上下翻页    {page+1} / {pages}";
        }
        statement.color=string.IsNullOrEmpty(words)&&live?Soft:Ink;
    }
    static string Lines(string msg,int start)
    {
        int n=Mathf.Min(Page,msg.Length-start);
        return n<=Line?msg.Substring(start,n):msg.Substring(start,Line)+"\n"+msg.Substring(start+Line,n-Line);
    }
    public void Stage(string label)
    {
        if(mode==SheetMode.Streaming && observation.Length==0)
            statement.text=string.IsNullOrEmpty(label)?"正在核对照片与说明":label;
    }
    public void Animate(float now,float dt,float age)
    {
        bool responding=mode==SheetMode.Streaming||mode==SheetMode.Found||mode==SheetMode.Duplicate||mode==SheetMode.Retry;
        float rate=1-Mathf.Exp(-dt*14);
        response=Mathf.Lerp(response,responding?1:0,rate);
        bool done=mode==SheetMode.Found||mode==SheetMode.Duplicate;
        fold=Mathf.Lerp(fold,done && now-began>1.25f?1:0,rate);
        upper.alpha=1-fold;quote.alpha=response;
        paper.anchoredPosition=new Vector2(-202*response,0);
        paper.localScale=Vector3.one*(1-.34f*response);
        paper.localRotation=Quaternion.Euler(0,0,Mathf.Lerp(-5,-1.7f,Ease(age/.45f))+response*2.5f);
        upper.transform.localPosition=new Vector3(0,69-35*response-100*fold,0);
        body.anchoredPosition=new Vector2(0,-257+38*response-86*fold);
        spinner.transform.localRotation=Quaternion.Euler(0,0,-now*275);
        print.color=Color.Lerp(new Color(.84f,.84f,.84f,.12f),White,Ease(age/.58f));
        if(mode==SheetMode.Streaming && visible<observation.Length)
        {
            reveal+=dt*45;int amount=(int)reveal;reveal-=amount;
            visible=Mathf.Min(visible+amount,observation.Length);
            statement.text=Lines(observation.Substring(0,visible),0);
        }
    }
}
