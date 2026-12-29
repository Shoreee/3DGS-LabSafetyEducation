using UnityEngine;

// Freeze both the palette and the grip origin on opening. The hand's
// translation alone drives the cursor. Head motion, wrist roll and either
// thumbstick never change the choice.
public sealed class WristPalette
{
    public const float Pixel=.00036f, Radius=202;
    public bool Open { get; private set; }
    public bool ByButton { get; private set; }
    public int Choice { get; private set; }=-1;
    public Pose Panel { get; private set; }
    public Vector2 Cursor { get; private set; }
    Vector3 start;
    float raisedTime;
    bool latched,wasDown;
    public static Vector2 Direction(int index) => index==0?Vector2.left:index==1?Vector2.up:Vector2.right;

    public void Cancel()
    {
        Open=false; raisedTime=0; Choice=-1;
        latched=true; Cursor=Vector2.zero;
    }
    void Begin(Transform head,Vector3 hand,bool button)
    {
        start=hand;Open=true;ByButton=button;Choice=-1;Cursor=Vector2.zero;
        var pos=head.InverseTransformPoint(hand);
        // Keep the palette above the controller cap. If the arm rests at
        // the side, bring the display into view but keep the hand origin.
        var point=new Vector3(pos.x,pos.y+.061f,pos.z-.048f);
        point.z=Mathf.Clamp(point.z,.34f,.70f);
        point.x=Mathf.Clamp(point.x,-.63f*point.z,.63f*point.z);
        point.y=Mathf.Clamp(point.y,-.36f*point.z,.28f*point.z);
        point=head.TransformPoint(point);
        Panel=new Pose(point,Quaternion.LookRotation(point-head.position,head.up));
    }
    void Sample(Vector3 hand)
    {
        var delta=Quaternion.Inverse(Panel.rotation)*(hand-start);
        var shift=new Vector2(delta.x,delta.y);
        Cursor=Vector2.ClampMagnitude(shift/Pixel,Radius);
        // Ignore a depth excursion or a large reach outside this instrument.
        // Magnets overlap neither each other nor the neutral centre.
        if(Mathf.Abs(delta.z)>.16f || shift.sqrMagnitude>.22f*.22f)
        {Choice=-1;Cursor=Vector2.zero;return;}
        if(Choice>=0 && (Cursor-Direction(Choice)*Radius).sqrMagnitude<123*123) return;
        Choice=-1;
        for(int i=0;i<3;i++)
            if((Cursor-Direction(i)*Radius).sqrMagnitude<97*97){Choice=i;break;}
    }

    // A release can commit only a previously highlighted choice. If a pose,
    // button feature or tracking goes away it is a cancellation, never Y up.
    public int Step(Transform head,Pose grip,bool valid,bool buttonAvailable,bool down,bool trigger,float dt)
    {
        bool pressed=down&&!wasDown, released=!down&&wasDown;
        wasDown=down;
        if(!valid || (Open && ByButton && !buttonAvailable)){Cancel();return -1;}
        var pos=head.InverseTransformPoint(grip.position);
        float palm=Vector3.Dot(grip.rotation*Vector3.right,Vector3.up);
        bool raised=pos.z>.18f && pos.y>(Open?-.40f:-.28f) && pos.y<.36f &&
                    Mathf.Abs(pos.x)<pos.z && palm>(Open?.36f:.60f);
        if(!raised&&!down)latched=false;
        raisedTime=raised&&!latched?raisedTime+dt:0;
        if(pressed || !Open)
        {
            if(pressed || raisedTime>.18f) Begin(head,grip.position,down);
            return -1;
        }
        if(!ByButton && !raised){Cancel();return -1;}
        int prior=Choice;
        Sample(grip.position);
        if((ByButton && released) || (!ByButton && trigger && Choice>=0))
        {
            int confirmed=prior==Choice?Choice:-1;
            Cancel();
            return confirmed;
        }
        return -1;
    }
}
