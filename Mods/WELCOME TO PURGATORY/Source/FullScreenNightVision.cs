// Night vision without the black oval around it.
// The game's effect turns everything green, then blacks out whatever is far from the middle of the picture. The two can't be
// separated from outside, so the picture is first put in the middle of a larger one, where the effect leaves it clear,
// and then cut back out. Same colours and brightness, no border.
using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.PostProcessing;

namespace FullScreenNightVision
{
    public class Init : IModApi
    {
        public void InitMod(Mod _modInstance)
        {
            try
            {
                new Harmony("local.fullscreennightvision").PatchAll(Assembly.GetExecutingAssembly());
                Log.Out("[FullScreenNightVision] ready");
            }
            catch (Exception e) { Log.Warning("[FullScreenNightVision] could not start, night vision keeps its border: " + e); }
        }
    }

    public static class Fit
    {
        // Border needed on each side, as a share of the picture. The effect is clear up to 0.45 from the middle;
        // the corners of the picture end up at 0.7071 / (1 + 2 * 0.3) = 0.442
        public const float Margin = 0.3f;

        public static int Pad(int size) { return Mathf.CeilToInt(size * Margin); }
        public static Vector2 InScale(int w, int h) { return new Vector2((w + 2f * Pad(w)) / w, (h + 2f * Pad(h)) / h); }
        public static Vector2 InOffset(int w, int h) { return new Vector2(-(float)Pad(w) / w, -(float)Pad(h) / h); }
        public static Vector2 OutScale(int w, int h) { return new Vector2(w / (w + 2f * Pad(w)), h / (h + 2f * Pad(h))); }
        public static Vector2 OutOffset(int w, int h) { return new Vector2(Pad(w) / (w + 2f * Pad(w)), Pad(h) / (h + 2f * Pad(h))); }
    }

    [HarmonyPatch(typeof(ScreenEffects.ScreenEffect), "Render")]
    public static class DrawNightVision
    {
        static readonly int Before = Shader.PropertyToID("_FullScreenNV_Before");
        static readonly int After = Shader.PropertyToID("_FullScreenNV_After");
        static bool failed;

        static bool Prefix(ScreenEffects.ScreenEffect __instance, PostProcessRenderContext __0)
        {
            if (failed || __instance.Name != "NightVision" || __instance.Material == null) return true;
            int w = __0.width, h = __0.height;
            if (w <= 0 || h <= 0) return true;
            int bw = w + 2 * Fit.Pad(w), bh = h + 2 * Fit.Pad(h);
            if (bw > SystemInfo.maxTextureSize || bh > SystemInfo.maxTextureSize) return true;
            try
            {
                CommandBuffer cmd = __0.command;
                __instance.Material.SetFloat("Intensity", Mathf.Clamp01(__instance.Intensity));
                cmd.GetTemporaryRT(Before, bw, bh, 0, FilterMode.Bilinear, __0.sourceFormat);
                cmd.GetTemporaryRT(After, bw, bh, 0, FilterMode.Bilinear, __0.sourceFormat);
                cmd.Blit(__0.source, Before, Fit.InScale(w, h), Fit.InOffset(w, h));
                cmd.Blit(Before, After, __instance.Material);
                cmd.Blit(After, __0.destination, Fit.OutScale(w, h), Fit.OutOffset(w, h));
                cmd.ReleaseTemporaryRT(Before);
                cmd.ReleaseTemporaryRT(After);
                return false;
            }
            catch (Exception e)
            {
                failed = true;
                Log.Warning("[FullScreenNightVision] turned off, night vision keeps its border: " + e);
                return true;
            }
        }
    }
}
