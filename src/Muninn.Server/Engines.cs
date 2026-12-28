namespace Muninn.Server;

/// <summary>The AI helpers of a process that makes films: the engine of the app, the agent server and its jobs use the same ones.</summary>
internal static class Engines
{
    public static void Use()
    {
        Muninn.Core.Looks.PhotoEnhancers.Default = new Muninn.Analysis.Enhance.RealEsrganUpscaler();
        Muninn.Core.Looks.PhotoRestorers.Default = new Muninn.Analysis.Enhance.FaceRestorer();
        Muninn.Core.Looks.PhotoColorizers.Default = new Muninn.Analysis.Enhance.DdColorizer();
        Muninn.Core.Looks.PhotoStylizers.Default = new Muninn.Analysis.Style.OnnxStylizer();
        Muninn.Core.Looks.PhotoErasers.Default = new Muninn.Analysis.Erase.LamaEraser();
        Muninn.Core.Looks.PhotoDetailers.Default = new Muninn.Analysis.Erase.PhotoDetailer();
        Muninn.Core.Looks.PhotoDepth3ds.Default = new Muninn.Analysis.Depth.Depth3dBaker();
        Muninn.Core.Looks.PhotoRetouchers.Default = new Muninn.Analysis.Retouch.PhotoRetoucher();
        Muninn.Core.Media.SoundSeparators.Default = new Muninn.Analysis.Audio.DemucsSeparator();
        Muninn.Core.Media.MotionInterpolation.Current = new Muninn.Analysis.Video.RifeInterpolator();
    }
}
