using System;
using System.Collections;
using System.Collections.Generic;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.InputSystem;

public sealed partial class MarketView
{
    void ReviewKeys(Keyboard keys)
    {
        int size=AdventureActor.Data.frameSize;
        var mode=AdventureActor.Sampling;
        if(keys.f6Key.wasPressedThisFrame) size=128;
        else if(keys.f7Key.wasPressedThisFrame) size=256;
        else if(keys.f9Key.wasPressedThisFrame) size=512;
        else if(keys.f10Key.wasPressedThisFrame)
            mode=mode==FilterMode.Bilinear ? FilterMode.Point : FilterMode.Bilinear;
        else return;
        bool changed=size!=AdventureActor.Data.frameSize;
        AdventureActor.Select(size,mode);
        if(changed) StartCoroutine(ReleasePreviousTier());
    }

    static IEnumerator ReleasePreviousTier()
    {
        // Give every billboard a LateUpdate to detach its previous sprites.
        yield return new WaitForEndOfFrame();
        yield return Resources.UnloadUnusedAssets();
    }

    Keyboard qaKeyboard;
    IEnumerator PressF8()
    {
        InputSystem.QueueStateEvent(qaKeyboard,new UnityEngine.InputSystem.LowLevel.KeyboardState(Key.F8));
        yield return null;
        InputSystem.QueueStateEvent(qaKeyboard,new UnityEngine.InputSystem.LowLevel.KeyboardState());
        yield return null;
        yield return new WaitForEndOfFrame();
    }

    IEnumerator InspectPaperdoll()
    {
        qaMouse=InputSystem.AddDevice<Mouse>();
        qaKeyboard=InputSystem.AddDevice<Keyboard>();
        orbit=-35;
        yield return new WaitUntil(()=>self);
        yield return new WaitForSecondsRealtime(1.5f);
        // Freeze environmental animation for RGB comparisons in this QA player only.
        // Input updates, network and camera zoom use real time.
        Time.timeScale=0;
        var actor=self.Actor;
        foreach (int size in new[]{128,256,512})
        foreach (var mode in new[]{FilterMode.Point,FilterMode.Bilinear})
        {
            AdventureActor.Select(size,mode);
            foreach (int zoom in new[]{0,5,-4})
            {
                SetZoom(zoom);
                yield return new WaitForSecondsRealtime(.65f);
                string id=$"{size}-{mode}-{zoom}";
                var idle=AdventureActor.Data.animations[0].frames[0];
                if (actor.Current!=idle || actor.Layered) throw new InvalidOperationException("Expected South Idle");
                AdventureChecks.Capture(id+"-off");
                yield return null;
                yield return PressF8();
                if (!actor.Layered || actor.Current.texture==idle.texture || actor.Current.texture.filterMode!=mode)
                    throw new InvalidOperationException("F8 did not assemble the expected tier");
                AdventureChecks.Capture(id+"-on");
                yield return null;
                if (zoom==0 && mode==FilterMode.Bilinear) yield return AdventureChecks.VerifyAssembly(actor,idle);
                yield return PressF8();
                if (actor.Current!=idle || actor.Layered) throw new InvalidOperationException("F8 did not restore Idle");
                Debug.Log("F8_PAIR PASS "+id);
            }
        }
        Debug.Log("F8_REVIEW PASS");
        Application.Quit();
    }

    IEnumerator InspectSprites()
    {
        qaMouse=InputSystem.AddDevice<Mouse>();
        orbit=-35;
        yield return new WaitUntil(()=>self);
        yield return new WaitForSecondsRealtime(1.5f);
        var rig=AdventureActor.Data;
        int size=rig.frameSize;
        AdventureChecks.VerifyTextures();
        var wait=new WaitForSecondsRealtime(.48f);
        Debug.Log($"SPRITE_MEMORY size={size} raw={rig.TextureBytes} profiler={rig.AllocatedBytes} totalTextures={Texture.currentTextureMemory}");
        foreach(var mode in new[]{FilterMode.Point,FilterMode.Bilinear})
        {
            AdventureActor.Select(size,mode);
            foreach(int zoom in new[]{0,5,-4})
            {
                SetZoom(zoom);
                yield return wait;
                var actor=self.Actor;
                Debug.Assert(actor.Current.texture.filterMode==mode && actor.Sector==0 && !actor.Walking,"Filter or facing mismatch");
                Vector3 feet=self.transform.position;
                float px=Vector3.Distance(cam.WorldToScreenPoint(feet),cam.WorldToScreenPoint(feet+cam.transform.up*1.953125f));
                Debug.Log($"SPRITE_VIEW size={size} mode={mode} step={zoom} px={px:F3}");
                AdventureChecks.Capture($"{size}-{mode}-{zoom}");
                yield return wait;
            }
            SetZoom(0);
            yield return wait;
            yield return SampleCrowd(mode);
        }
        self.Actor.ShowNeutral(true);
        yield return wait;
        Debug.Assert(self.Actor.Layered,"South layer mismatch");
        AdventureChecks.Capture($"{size}-layers");
        yield return wait;
        self.Actor.ShowNeutral(false);
        yield return InspectDiagonals();
        // Exercise an in-place switch and check both the stack and the body.
        foreach(int n in new[]{128,256,512,size})
        {
            AdventureActor.Select(n,FilterMode.Bilinear);
            yield return new WaitForEndOfFrame();
            Debug.Assert(self.Actor.Current.texture.width==n && self.Actor.Part(2).sprite.texture.width==n &&
                self.Actor.Current.bounds.size.y==2 && self.Actor.Socket(0).localPosition==Vector3.zero,"Tier switch mismatch");
        }
        Debug.Log("SPRITE_BENCH PASS");
        Application.Quit();
    }

    IEnumerator SampleCrowd(FilterMode mode)
    {
        // Local render-only replicas. They never enter the network actor table.
        var copies=new List<DirectionalSpriteController>();
        using var draws=ProfilerRecorder.StartNew(ProfilerCategory.Render,"Draw Calls Count");
        using var batches=ProfilerRecorder.StartNew(ProfilerCategory.Render,"Total Batches Count");
        var timing=new FrameTiming[1];
        foreach(int count in new[]{1,10,50,100})
        {
            while(copies.Count<count-1)
            {
                int i=copies.Count;
                var copy=new GameObject("QA replica").AddComponent<DirectionalSpriteController>();
                copy.Init(this,new Vector3((i%11-5)*.73f,0,(i/11-4)*.96f));
                copies.Add(copy);
            }
            int measured=0;
            double cpu=0,gpu=0;
            var times=new float[90];
            for(int frame=-30;frame<times.Length;frame++)
            {
                foreach(var copy in copies) copy.Face(cam,scale);
                FrameTimingManager.CaptureFrameTimings();
                yield return null;
                if(frame<0)continue;
                times[frame]=Time.unscaledDeltaTime*1000;
                if(FrameTimingManager.GetLatestTimings(1,timing)>0)
                {
                    cpu+=timing[0].cpuFrameTime;
                    gpu+=timing[0].gpuFrameTime;
                    measured++;
                }
            }
            Array.Sort(times);
            Debug.Log($"SPRITE_PERF size={AdventureActor.Data.frameSize} mode={mode} actors={count} samples={measured} median={times[45]:F3} p95={times[85]:F3} cpu={cpu/Math.Max(measured,1):F3} gpu={gpu/Math.Max(measured,1):F3} draws={draws.LastValue} batches={batches.LastValue}");
        }
        foreach(var copy in copies) Destroy(copy.gameObject);
        yield return null;
    }

    IEnumerator InspectPair(bool lead)
    {
        qaMouse=InputSystem.AddDevice<Mouse>();
        orbit=-35;
        yield return new WaitUntil(()=>self && actors.Count==2);
        var target=self;
        if(!lead) foreach(var peer in actors.Values) if(peer!=self) target=peer;
        string role=lead?"lead":"observer";
        if(lead)
        {
            yield return new WaitForSecondsRealtime(2);
            link.Walk(grid.id,0,new Vector3(-3,0,-3));
        }
        bool walking=false;
        float deadline=Time.realtimeSinceStartup+10;
        while(Time.realtimeSinceStartup<deadline)
        {
            yield return new WaitForEndOfFrame();
            var actor=target.Actor;
            if(actor.Walking && actor.Sector==7 && !actor.Mirrored && actor.Frame>=1 && !walking)
            {
                walking=true;
                AdventureChecks.Capture(role+"-move");
            }
            if(walking && !actor.Walking && target.Confirmed.x< -2.99f)
            {
                Debug.Assert(actor.Sector==7 && actor.Frame==0 && !actor.Mirrored,"Pair pose mismatch");
                Debug.Log($"SPRITE_PAIR {role} {target.Confirmed} {actor.Current.name} {actor.Current.texture.width} {actor.Current.texture.filterMode}");
                AdventureChecks.Capture(role+"-stop");
                yield return new WaitForSecondsRealtime(1);
                Application.Quit();
                yield break;
            }
        }
        throw new InvalidOperationException("Pair movement timeout");
    }
}
