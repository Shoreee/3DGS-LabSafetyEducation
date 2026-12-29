using UnityEngine;
using UnityEngine.UI;
using static WorkshopUI;

public sealed class InspectionHud
{
    readonly WorkshopUI ui;
    public readonly HandInstruments hands;
    readonly CanvasGroup menu,progress,notice,photo;
    readonly Text place,objective,keys,amount,tip,section;
    readonly RectTransform pointer;
    readonly Image[] pages=new Image[3];
    string roomName,summary;
    int page;
    bool canPage=true;
    readonly Image enterButton,arc,flash;
    public readonly ReviewSheet sheet;
    readonly RectTransform card,callout;
    bool browsing,inspecting,hasPrint;
    float revealed,entered,exposed,changed=-10,printedAt,hiddenAt;
    float target;
    Texture2D texture;
    public InspectionHud(Text existing,Transform origin,Camera cam)
    {
        var root=(RectTransform)existing.transform.parent;
        root.gameObject.layer=existing.gameObject.layer=InspectionCamera.HudLayer;
        existing.gameObject.SetActive(false);
        root.GetComponent<Canvas>().sortingOrder=9;
        ui=new WorkshopUI(existing.font);
        hands=new HandInstruments(ui,origin,cam);

        menu=Group(root,"场景入口");
        var pane=menu.transform;
        ui.Sheet(pane,0,0,568,318,49);
        ui.Sheet(pane,-340,0,78,238,39);
        pointer=ui.Satin(pane,-340,72,59).rectTransform;
        pages[0]=ui.Icon(pane,Mark.Pin,-340,72,35,Ink);
        pages[1]=ui.Icon(pane,Mark.Camera,-340,0,34,Ink);
        pages[2]=ui.Icon(pane,Mark.Mic,-340,-72,33,Ink);
        section=ui.Label(pane,"安全巡检",-8,105,23,444,Soft,TextAnchor.MiddleLeft);
        ui.Label(pane,"右摇杆上下翻页",138,105,19,170,Soft,TextAnchor.MiddleRight);
        place=ui.Label(pane,"工坊一楼",-8,42,52,444,Ink,TextAnchor.MiddleLeft,true);
        objective=ui.Label(pane,"",-8,-16,23,444,Soft,TextAnchor.MiddleLeft);
        enterButton=ui.Box(pane,0,-94,474,72,36,Ink);
        ui.Box(pane,-194,-94,43,43,22,White);ui.Label(pane,"A",-194,-94,24,45,Ink,TextAnchor.MiddleCenter,true);
        ui.Label(pane,"进入工坊",0,-94,26,265,White);
        ui.Icon(pane,Mark.Right,189,-94,28,White);
        progress=Group(root,"巡检进度");
        ui.Sheet(progress.transform,0,0,316,75,38);
        arc=ui.Ring(progress.transform,-114,0,46,Steel,0);
        arc.transform.SetSiblingIndex(4);
        var track=ui.Ring(progress.transform,-114,0,46,Alpha(Ink,.15f));track.transform.SetSiblingIndex(3);
        ui.Label(progress.transform,"巡检",-40,0,25,90,Ink,TextAnchor.MiddleCenter,true);
        ui.Box(progress.transform,14,0,1.6f,26,0,Alpha(Ink,.2f));
        amount=ui.Label(progress.transform,"",78,1,25,110,Ink);
        keys=ui.Label(progress.transform,"",0,-71,21,815,White);
        var outline=keys.gameObject.AddComponent<Shadow>();
        outline.effectColor=new Color(0,0,0,.77f);outline.effectDistance=new Vector2(0,-2);
        notice=Group(root,"提示");
        callout=(RectTransform)notice.transform;
        tip=ui.Label(callout,"",0,0,26,1040,Ink);
        ui.Sheet(callout,0,0,500,72,36);
        tip.transform.SetAsLastSibling();
        flash=ui.Box(root,0,0,5500,4500,0,Color.clear,"快门闪光");flash.enabled=false;

        photo=Group(root,"相纸");
        card=(RectTransform)photo.transform;
        sheet=new ReviewSheet(ui,card);
        photo.gameObject.SetActive(false);
    }

    public void Menu(string name,int tasks,bool multiple)
    {
        if(browsing && roomName==name)return;
        browsing=true;entered=Time.unscaledTime;roomName=name;
        summary=multiple?"左右切换场景":tasks>0?$"找到 {tasks} 处隐患，拍照并说明原因":"自由取景";
        page=0;PageContent();
        Show("");
    }
    public void MenuStep(float axis)
    {
        if(Mathf.Abs(axis)<.3f) canPage=true;
        if(!canPage || Mathf.Abs(axis)<.65f)return;
        canPage=false;page=(page+(axis>0?2:1))%3;PageContent();
    }
    void PageContent()
    {
        place.text=page==0?roomName:page==1?"右手取景":"说出隐患";
        objective.text=page==0?summary:page==1?"按 A 开关取景框，扣右扳机拍照":"按 A 确认字幕，捏握把可以重说";
        section.text=page==0?"安全巡检":page==1?"拍照":"语音";
        for(int i=0;i<pages.Length;i++)pages[i].color=i==page?Ink:Soft;
    }
    public void ChangeMode(bool inspect)
    {
        browsing=false;inspecting=inspect;hands.Clear();ClearPhoto(true);Show("");
        if(!inspect) {target=0;arc.fillAmount=0;}
        Finder(false);
    }
    public void Finder(bool open) => keys.text=open?"":"A   取景        按住 Y 移动左手选择";
    public void Progress(int found,int total)
    {
        amount.text=total>0?$"{found} / {total}":"自由";
        target=total>0?found/(float)total:0;
        changed=Time.unscaledTime;
    }
    public void Show(string text)
    {
        text??="";
        if(text.Length==0){revealed=0;return;}
        if(tip.text!=text || revealed==0)
        {
            tip.text=text; notice.alpha=0;
            if(!string.IsNullOrEmpty(text))
            {
                float w=Mathf.Clamp(tip.preferredWidth+78,172,1120);
                for(int i=0;i<3;i++)
                {
                    var r=(RectTransform)callout.GetChild(i);
                    r.sizeDelta=new Vector2(w+(i==0?20:i==1?2:0),r.sizeDelta.y);
                }
            }
        }
        revealed=1;
    }
    public void Expose(Texture2D image)
    {
        ClearPhoto(true);
        texture=image;sheet.SetPhoto(image);
        hasPrint=true;
        exposed=printedAt=Time.unscaledTime;photo.gameObject.SetActive(true);Show("");
    }
    public void Animate(float now,float dt)
    {
        float rate=1-Mathf.Exp(-dt*19);
        pointer.anchoredPosition=Vector2.Lerp(pointer.anchoredPosition,new Vector2(-340,72*(1-page)),rate);
        menu.alpha=Mathf.MoveTowards(menu.alpha,browsing?1:0,dt*6);
        float enter=Ease((now-entered)/.44f);
        menu.transform.localScale=Vector3.one*(.86f+.14f*enter);
        menu.transform.localPosition=new Vector3(20,(enter-1)*56+(1-menu.alpha)*18,0);
        enterButton.color=Color.Lerp(Ink,Soft,.08f+.06f*Mathf.Sin(now*2.4f));
        progress.alpha=Mathf.Lerp(progress.alpha,inspecting&&!hasPrint&&!hands.ToolsVisible?1:0,rate);
        float ping=Mathf.Clamp01((now-changed)/.52f);
        progress.transform.localPosition=new Vector3(0,422+(1-progress.alpha)*55,0);
        progress.transform.localScale=Vector3.one*(1+.05f*Mathf.Sin(ping*Mathf.PI));
        arc.fillAmount=Mathf.MoveTowards(arc.fillAmount,target,dt*1.4f);
        notice.alpha=Mathf.Lerp(notice.alpha,revealed,rate);
        callout.anchoredPosition=new Vector2(0,(inspecting?-395:0)-(1-notice.alpha)*24);
        callout.localScale=Vector3.one*(.95f+.05f*notice.alpha);
        if(!photo.gameObject.activeSelf)return;
        float elapsed=now-exposed;
        float settle=Ease((now-printedAt)/.45f);
        float exit=hasPrint?0:Mathf.Clamp01((now-hiddenAt)/.2f);
        float alpha=.34f*Mathf.Pow(Mathf.Clamp01(1-elapsed/.145f),2);
        flash.enabled=alpha>0;flash.color=Alpha(White,alpha);
        photo.alpha=Mathf.Clamp01(elapsed/.16f)*(1-exit);
        card.anchoredPosition=new Vector2(0,Mathf.Lerp(38,0,settle)-exit*exit*100);
        card.localScale=Vector3.one*(.62f+.38f*settle-.1f*exit);
        sheet.Animate(now,dt,elapsed);
        if(exit>=1)ClearPhoto(true);
    }
    public void ClearPhoto(bool immediate=false)
    {
        if(!immediate && hasPrint){hasPrint=false;hiddenAt=Time.unscaledTime;return;}
        if(!immediate)return;
        hasPrint=false;photo.gameObject.SetActive(false);flash.enabled=false;
        sheet.SetPhoto(null);if(texture)Object.Destroy(texture);texture=null;
    }
    public void Dispose() {ClearPhoto(true);hands.Dispose();ui.Dispose();}
}
