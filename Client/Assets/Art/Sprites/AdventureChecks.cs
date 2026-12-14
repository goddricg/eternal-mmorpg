using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using System.IO;

// Only executed by the isolated Windows market test.
internal static class AdventureChecks
{
    static void Require(bool result, string message)
    {
        if (!result) throw new InvalidOperationException("ADVENTURE_FAIL " + message);
    }

    static void Capture(string name)
    {
        ScreenCapture.CaptureScreenshot(Path.Combine(Application.dataPath,"..",name+".png"));
    }

    static void VerifyClips(AdventureActor actor)
    {
        string[] directions = { "South","SouthWest","West","NorthWest","North" };
        for (int sector=0; sector<8; sector++)
        {
            int row = Math.Min(sector,8-sector);
            bool mirror = sector > 0 && sector < 4;
            foreach (bool walk in new[] {false,true})
            {
                int count = walk ? 6 : 4;
                int fps = walk ? 9 : 4;
                string clip = walk ? "Walk" : "Idle";
                actor.Draw(sector,!walk,0);
                actor.Draw(sector,walk,1);
                for (int i=0; i<=count*2; i++)
                {
                    actor.Draw(sector,walk,1+(i+.001)/fps);
                    Require(actor.Current.name == $"{clip}_{directions[row]}_{i%count:00}", "order or timing");
                    Require(actor.Mirrored == mirror, "mirror");
                    actor.Draw(sector,walk,1+(i+.999)/fps);
                    Require(actor.Frame == i%count, "early frame");
                }
            }
            for (int i=0; i<6; i++)
            {
                Vector2 pt = AdventureActor.Data.anchors[6*row+i];
                Vector3 pos = actor.Socket(i).localPosition;
                Require(pos.x == (pt.x-64)*(mirror ? -1 : 1)/64 && pos.y == (128-pt.y)/64, "socket");
            }
        }
        Debug.Log("ADVENTURE_CLIPS PASS idle=32 walk=48 loops=2 sockets=48");
    }

    public static IEnumerator Run(DirectionalSpriteController self,
        Dictionary<int,DirectionalSpriteController> actors, Camera cam)
    {
        var a = self.Actor;
        var facing = self.Facing;
        self.CheckAngles(cam);
        VerifyClips(a);
        a.Draw(0,false,Time.timeAsDouble);
        Require(self.Facing == facing && a.Socket(0).localPosition==Vector3.zero, "facing or sole");
        a.ShowNeutral(true);
        yield return new WaitForEndOfFrame();
        Require(a.Layered,"South stack");
        int[] order = {1,3,4,2,5,6,7};
        for (int i=0;i<7;i++)
        {
            var part = a.Part(i);
            Require(part.sortingOrder==order[i] && part.enabled==(i<5) && (part.sprite!=null)==(i<5), "layer "+i);
            Require(part.transform.localPosition.x==0 && part.transform.localPosition.y==0,"registration");
        }
        Require(a.Part(5).transform.parent==a.Socket(3) && a.Part(6).transform.parent==a.Socket(4),"equipment");
        Capture("south-layers");
        yield return null;
        a.SetLayerVisible(4,false);
        Require(!a.Part(4).gameObject.activeInHierarchy && a.Part(3).gameObject.activeInHierarchy,"visibility");
        a.SetLayerVisible(4,true);
        // Reuse a registered layer as a transient socket probe. Never render or persist it.
        a.ReplaceLayer(5,a.Part(4).sprite);
        a.Draw(0,false,Time.timeAsDouble);
        Require(a.Part(5).enabled && a.Part(5).transform.position==a.Socket(3).position,"probe");
        a.Draw(1,false,Time.timeAsDouble);
        Require(!a.Layered && !a.Part(5).enabled && a.Mirrored,"direction fallback");
        a.Draw(0,true,Time.timeAsDouble);
        Require(!a.Layered && !a.Part(5).enabled,"walk fallback");
        a.ReplaceLayer(5,null);
        a.ShowNeutral(false);
        Debug.Log("ADVENTURE_STACK PASS South only, slots empty");
        float deadline = Time.realtimeSinceStartup+8;
        int seen = 0;
        while (seen!=15 && Time.realtimeSinceStartup<deadline)
        {
            yield return new WaitForEndOfFrame();
            if (!a.Walking && a.Sector==0) seen |= 1<<a.Frame;
        }
        Require(seen==15,"Idle playback");
        Capture("south-idle");
        Debug.Log("ADVENTURE_PEER_READY");
        deadline=Time.realtimeSinceStartup+10;
        bool walked=false;
        while (Time.realtimeSinceStartup<deadline)
        {
            yield return new WaitForEndOfFrame();
            foreach (var peer in actors.Values)
            {
                if (peer==self) continue;
                if (peer.Actor.Walking && peer.Facing.x<-.9f && peer.Actor.Sector==6)
                {
                    if (!walked) Capture("peer-walk");
                    walked=true;
                }
                if (walked && !peer.Actor.Walking && peer.Confirmed.x < -1.99f)
                {
                    Debug.Log("ADVENTURE_PEER PASS West Walk to Idle");
                    yield break;
                }
            }
        }
        throw new InvalidOperationException("ADVENTURE_FAIL remote transition");
    }
}
