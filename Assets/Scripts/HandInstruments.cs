using UnityEngine;
using UnityEngine.UI;
using static WorkshopUI;

public sealed class HandInstruments
{
    readonly RectTransform lens,wrist,levelBar,focus;
    readonly RectTransform[] corners=new RectTransform[4], actions=new RectTransform[3];
    readonly Image[] buttons=new Image[3],icons=new Image[3],outlines=new Image[3];
    readonly CanvasGroup opening,grid,tools;
    readonly Image pressure,focusRing,gridDot;
    readonly Text toolTitle,toolUsage;
    readonly RectTransform cursor,tether;
    readonly Image cursorRing,centre;
    bool displayed;
    float openness,spread;
    bool showGrid=true;
    int active=-1;
    public bool Ready => openness>=.999f;
    public bool Grid => showGrid;
    public bool ToolsVisible => spread>0;
    public HandInstruments(WorkshopUI ui,Transform origin,Camera cam)
    {
        lens=Surface(origin,cam,"右手 · 光学取景框",OpticalFinder.Width/750,6);
        opening=Group(lens,"快门");
        var rim=opening.transform;
        grid=Group(rim,"三分线");
        for(int i=0;i<4;i++)
        {
            float x=(i%2==0?-1:1),y=i<2?1:-1;
            bool horizontal=i<2;
            float px=horizontal?0:x*375,py=horizontal?x*250:0;
            float w=horizontal?750:3.4f,h=horizontal?3.4f:500;
            ui.Box(rim,px,py,w+4,h+4,0,Alpha(Ink,.45f));
            ui.Box(rim,px,py,w,h,0,Alpha(White,.88f));
            ui.Box(grid.transform,px/3,py/3,horizontal?750:2.3f,horizontal?2.3f:500,0,Alpha(White,.43f));
            var corner=corners[i]=Node(rim,"角标",x*375,y*250);
            ui.Box(corner,-x*27,0,60,8,4,White);ui.Box(corner,0,-y*27,8,60,4,White);
        }
        focus=Node(rim,"焦点");focusRing=ui.Ring(focus,0,0,58,Alpha(White,.94f));
        ui.Box(focus,0,0,5,5,2.5f,White);
        levelBar=Node(rim,"水平仪",0,-206);
        ui.Box(levelBar,0,0,86,4,2,Alpha(Ink,.38f));
        ui.Box(levelBar,0,0,86,2,1,White);
        for(int i=-1;i<=1;i+=2)ui.Box(rim,i*65,-206,27,3,1.5f,White);
        ui.Sheet(rim,-293,289,166,54,27);ui.Icon(rim,Mark.Camera,-338,289,35,Ink);
        ui.Label(rim,"3 : 2",-272,290,26,78,Ink,TextAnchor.MiddleCenter,true);
        ui.Sheet(rim,0,-305,410,70,35);
        ui.Key(rim,"A",-163,-305,42);ui.Label(rim,"收起",-98,-305,28,76,Ink);
        ui.Box(rim,-34,-305,2,26,0,Alpha(Ink,.2f));
        ui.Label(rim,"扣扳机拍摄",80,-305,28,182,Ink);
        ui.Sheet(rim,435,0,84,244,42);
        ui.Icon(rim,Mark.Grid,435,75,41,Ink);gridDot=ui.Box(rim,459,99,10,10,5,Steel);
        pressure=ui.Ring(rim,435,0,72,Ink);ui.Box(rim,435,0,43,43,22,Ink);
        ui.Icon(rim,Mark.Level,435,-75,43,Soft);
        lens.gameObject.SetActive(false);

        wrist=Surface(origin,cam,"左腕 · 巡检工具",WristPalette.Pixel,7);
        tools=Group(wrist,"腕部菜单");
        ui.Ring(tools.transform,0,0,455,Alpha(White,.31f));
        ui.Sheet(tools.transform,0,338,464,79,40);
        toolTitle=ui.Label(tools.transform,"移动左手",-116,338,31,202,Ink,TextAnchor.MiddleCenter,true);
        ui.Box(tools.transform,-12,338,2,31,0,Alpha(Ink,.18f));
        toolUsage=ui.Label(tools.transform,"",105,338,26,218,Soft);
        tether=ui.Box(tools.transform,0,0,1,4,2,Alpha(White,.8f)).rectTransform;
        ui.Ring(tools.transform,0,0,60,Alpha(White,.6f));
        var marks=new[]{Mark.Camera,Mark.Grid,Mark.Hint};
        for(int i=0;i<3;i++)
        {
            var r=actions[i]=Node(tools.transform,"选项");
            ui.Sheet(r,0,0,106,106,53);
            buttons[i]=ui.Satin(r,0,0,104);buttons[i].color=Alpha(White,0);
            outlines[i]=ui.Ring(r,0,0,124,Alpha(White,0));
            icons[i]=ui.Icon(r,marks[i],0,0,56,Ink);
        }
        cursor=Node(tools.transform,"左柄位置");
        cursorRing=ui.Ring(cursor,0,0,42,White);
        centre=ui.Box(cursor,0,0,19,19,10,Ink);
        ui.Box(centre.transform,0,0,11,11,6,White);
        wrist.gameObject.SetActive(false);
    }
    public void ToggleGrid()=>showGrid=!showGrid;
    public void Clear()
    {
        openness=spread=0;active=-1;displayed=false;
        lens.gameObject.SetActive(false);wrist.gameObject.SetActive(false);
    }
    public void Frame(bool visible,OpticalFinder view,float pull,float dt)
    {
        if(visible) lens.SetPositionAndRotation(view.window.position,view.window.rotation);
        openness=Mathf.MoveTowards(openness,visible?1:0,dt/(visible?.24f:.14f));
        lens.gameObject.SetActive(openness>0);
        if(openness<=0) return;
        float u=Ease(openness);
        opening.alpha=Mathf.SmoothStep(0,1,openness*2);
        opening.transform.localScale=new Vector3(.26f+.74f*u,.06f+.94f*u,1);
        opening.transform.localPosition=new Vector3(158,-210,0)*(1-u);
        grid.alpha=Mathf.MoveTowards(grid.alpha,showGrid?1:0,dt*6);
        gridDot.color=showGrid?Steel:Alpha(Ink,.23f);
        for(int i=0;i<4;i++)
        {
            float t=Ease((openness-.052f*i)/.79f);
            corners[i].localScale=Vector3.one*(.24f+.76f*t);
        }
        if(!visible)return;
        pressure.fillAmount=1-.64f*pull;
        focus.localScale=Vector3.one*(1+.46f*(1-u)-pull*.32f);
        focusRing.color=Alpha(White,.68f+.32f*pull);
        levelBar.localRotation=Quaternion.Euler(0,0,-view.roll);
    }
    public void Radial(WristPalette palette,bool camera,float dt)
    {
        bool open=palette.Open;
        if(open)
        {
            if(!displayed)
            {
                wrist.SetPositionAndRotation(palette.Panel.position,palette.Panel.rotation);
                cursor.anchoredPosition=Vector2.zero;
                cursor.localScale=Vector3.one;
            }
            active=palette.Choice;
            toolUsage.text=palette.ByButton?(active<0?"松开 Y 取消":"松开 Y 确认"):"左扳机确认";
            var point=active>=0?WristPalette.Direction(active)*WristPalette.Radius:palette.Cursor;
            cursor.anchoredPosition=Vector2.Lerp(cursor.anchoredPosition,point,1-Mathf.Exp(-dt*64));
            float amount=1-Mathf.Exp(-dt*35);
            cursor.localScale=Vector3.Lerp(cursor.localScale,Vector3.one*(active>=0?3.65f:1),amount);
            centre.gameObject.SetActive(active<0);
            cursorRing.color=Alpha(White,active<0?.97f:.72f);
            var d=cursor.anchoredPosition;
            tether.anchoredPosition=d*.5f;
            tether.sizeDelta=new Vector2(d.magnitude,3.5f);
            tether.localRotation=Quaternion.Euler(0,0,Mathf.Atan2(d.y,d.x)*Mathf.Rad2Deg);
        }
        displayed=open;
        spread=Mathf.MoveTowards(spread,open?1:0,dt/(open?.24f:.15f));
        wrist.gameObject.SetActive(spread>0);if(spread<=0)return;
        tools.alpha=Mathf.SmoothStep(0,1,spread*1.6f);
        tools.transform.localScale=Vector3.one*(.58f+.42f*Ease(spread));
        if(open)toolTitle.text=active==0?(camera?"收起相机":"打开相机"):active==1?(showGrid?"隐藏网格":"显示网格"):active==2?"给我提示":"移动左手";
        for(int i=0;i<3;i++)
        {
            var target=i==active?1.15f:1;
            var t=Ease((spread-.07f*i)/.84f);
            float angle=Mathf.Deg2Rad*(180-i*90+22*(1-t));
            actions[i].localPosition=new Vector3(Mathf.Cos(angle),Mathf.Sin(angle),0)*(WristPalette.Radius*t);
            actions[i].localScale=Vector3.Lerp(actions[i].localScale,Vector3.one*target,1-Mathf.Exp(-dt*27));
            buttons[i].color=Color.Lerp(buttons[i].color,Alpha(White,active==i?1:0),1-Mathf.Exp(-dt*30));
            outlines[i].color=Color.Lerp(outlines[i].color,Alpha(White,active==i?.97f:0),1-Mathf.Exp(-dt*24));
            icons[i].color=Color.Lerp(icons[i].color,active==i?Ink:Soft,1-Mathf.Exp(-dt*30));
        }
    }
    public void Dispose(){Object.Destroy(lens.gameObject);Object.Destroy(wrist.gameObject);}
}
