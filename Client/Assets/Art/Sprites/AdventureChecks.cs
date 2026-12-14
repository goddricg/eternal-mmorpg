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

    internal static void Capture(string name)
    {
        ScreenCapture.CaptureScreenshot(Path.Combine(Application.dataPath,"..",name+".png"));
    }

    // Read the shipped RGBA texture. The market clips alpha below 0.42.
    static int InspectTexture(Sprite sprite, bool head, bool empty=false)
    {
        var request = UnityEngine.Rendering.AsyncGPUReadback.Request(sprite.texture,0);
        request.WaitForCompletion();
        Require(!request.hasError,"GPU readback");
        var pixels = request.GetData<Color32>();
        int n = sprite.texture.width;
        int left=n, right=-1, top=n, bottom=-1;
        for (int y=0; y<(head ? 43*n/128 : n); y++)
            for (int x=0; x<n; x++)
            {
                int alpha=pixels[(n-1-y)*n+x].a;
                if (alpha < (empty ? 1 : 108)) continue;
                left=Math.Min(left,x);
                right=Math.Max(right,x);
                top=Math.Min(top,y);
                bottom=y;
            }
        if (empty) Require(right<0,"occupied hand");
        else if (!head)
        {
            Require(bottom==n-1 && n-top==125*n/128 && right-left+1==52*n/128,"front bounds");
            Require(sprite.bounds.size.x==2 && sprite.bounds.size.y==2,"world frame");
            Debug.Log($"SPRITE_FRONT {n} width={right-left+1} height={n-top} units={(n-top)/sprite.pixelsPerUnit:F6}");
        }
        return right-left+1;
    }

    static Color32[] Pixels(Sprite frame)
    {
        var request=UnityEngine.Rendering.AsyncGPUReadback.Request(frame.texture,0);
        request.WaitForCompletion();
        Require(!request.hasError,"F8 readback");
        return request.GetData<Color32>().ToArray();
    }

    internal static IEnumerator VerifyAssembly(AdventureActor actor, Sprite idle)
    {
        var baseline=Pixels(idle);
        int Changes(bool visibleOnly=false)
        {
            var actual=Pixels(actor.Current);
            Require(actual.Length==baseline.Length,"F8 dimensions");
            int count=0;
            for (int i=0; i<actual.Length; i++)
                if ((!visibleOnly || baseline[i].a>=108 || actual[i].a>=108) &&
                    !actual[i].Equals(baseline[i])) count++;
            return count;
        }
        Require(Changes()==0,"registered RGBA");
        for (int i=0; i<5; i++)
        {
            actor.SetLayerVisible(i,false);
            yield return new WaitForEndOfFrame();
            int changed=Changes(true);
            Require(changed>0,"missing layer contribution "+i);
            Debug.Log($"F8_SLOT size={idle.texture.width} slot={i+1} changed={changed}");
            if (idle.texture.width==512)
            {
                Capture("F8-without-"+(i+1));
                yield return null;
            }
            actor.SetLayerVisible(i,true);
            yield return new WaitForEndOfFrame();
            Require(Changes()==0,"layer restore "+i);
        }
        actor.NoteCombat(Time.timeAsDouble);
        actor.Draw(0,false,Time.timeAsDouble);
        Require(!actor.Layered && actor.Current==idle,"combat fallback");
        actor.ClearCombat();
        actor.Draw(0,false,Time.timeAsDouble);
        Require(actor.Layered && actor.Current!=idle && Changes()==0,"combat restore");
        Debug.Log($"F8_RGBA PASS size={idle.texture.width} pixels={baseline.Length} different=0");
    }

    internal static void VerifyTextures()
    {
        var rig=AdventureActor.Data;
        InspectTexture(rig.animations[0].frames[0],false);
        InspectTexture(rig.parts[5],false,true);
        InspectTexture(rig.parts[6],false,true);
        foreach (var clip in rig.animations)
        {
            for (int i=0; i<clip.count; i++)
            {
                var sprite=clip.frames[clip.count+i];
                int width=InspectTexture(sprite,true);
                int reference=rig.frameSize==512 ? 205 : rig.frameSize==256 ? 103 : 52;
                Require(Math.Abs(width-reference)<=reference*.02,"diagonal head width");
                Debug.Log($"ADVENTURE_HEAD {sprite.name} width={width}");
            }
        }
    }

    static void VerifyClips(AdventureActor actor)
    {
        string[] directions = { "South","SouthWest","West","NorthWest","North" };
        for (int sector=0; sector<8; sector++)
        {
            int row = Math.Min(sector,8-sector);
            bool mirror = sector > 0 && sector < 4;
            actor.ClearCombat();
            actor.Draw(sector,false,0);
            actor.Draw(sector,false,.8);
            Require(actor.Frame==0,"rest pose");
            foreach (bool walk in new[] {false,true})
            {
                int count = walk ? 6 : 4;
                int fps = walk ? 9 : 4;
                string clip = walk ? "Walk" : "Idle";
                actor.Draw(sector,!walk,0);
                actor.NoteCombat(1);
                actor.Draw(sector,walk,1);
                for (int i=0; i<=count*2; i++)
                {
                    if (i==count) actor.NoteCombat(1+(double)i/fps);
                    actor.Draw(sector,walk,1+(i+.001)/fps);
                    Require(actor.Current.name == $"{clip}_{directions[row]}_{i%count:00}", "order or timing");
                    Require(actor.Mirrored == mirror, "mirror");
                    actor.Draw(sector,walk,1+(i+.999)/fps);
                    Require(actor.Frame == i%count, "early frame");
                }
            }
            actor.Draw(sector,false,2.7);
            actor.Draw(sector,false,2.99);
            Require(actor.Frame==1,"combat after walk");
            actor.Draw(sector,false,4.1);
            Require(actor.Frame==0,"combat timeout");
            actor.ClearCombat(); // The live clock may still be behind the simulated one.
            for (int i=0; i<6; i++)
            {
                Vector2 pt = AdventureActor.Data.anchors[6*row+i];
                Vector3 pos = actor.Socket(i).localPosition;
                float ppu=AdventureActor.Data.ppu;
                Require(pos.x == (pt.x-ppu)*(mirror ? -1 : 1)/ppu && pos.y == (2*ppu-pt.y)/ppu, "socket");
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
        VerifyTextures();
        VerifyClips(a);
        a.Draw(0,false,Time.timeAsDouble);
        Require(self.Facing == facing && a.Socket(0).localPosition==Vector3.zero, "facing or sole");
        a.ShowNeutral(true);
        yield return new WaitForEndOfFrame();
        Require(a.Layered && a.Current.texture!=AdventureActor.Data.animations[0].frames[0].texture,"South stack");
        int[] order = {1,3,4,2,5,6,7};
        for (int i=0;i<7;i++)
        {
            var part = a.Part(i);
            Require(part.sortingOrder==order[i] && !part.enabled && part.gameObject.activeSelf && (part.sprite!=null)==(i<5), "layer "+i);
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
        float deadline = Time.realtimeSinceStartup+1.2f;
        while (Time.realtimeSinceStartup<deadline)
        {
            yield return new WaitForEndOfFrame();
            Require(!a.Walking && a.Sector==0 && a.Frame==0,"stationary Idle");
        }
        Debug.Log("ADVENTURE_REST PASS stationary and combat timing");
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
