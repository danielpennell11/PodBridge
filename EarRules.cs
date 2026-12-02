namespace PodBridge;

public enum EarAction { None, Pause, Resume }

/// <summary>When to pause and resume as AirPods go in and out of your ears (counts of buds in ear, 0–2).</summary>
internal static class EarRules
{
    public static EarAction Decide(int before, int now, bool onlyWhenBothOut, bool somethingPaused)
    {
        if (onlyWhenBothOut)
        {
            // keep playing with one in; pause when the last one comes out, resume when one goes back in
            if (before > 0 && now == 0) return EarAction.Pause;
            if (before == 0 && now > 0 && somethingPaused) return EarAction.Resume;
            return EarAction.None;
        }
        // default: pause as soon as either comes out, resume once both are back in
        if (before == 2 && now < 2) return EarAction.Pause;
        if (now == 2 && before < 2 && somethingPaused) return EarAction.Resume;
        return EarAction.None;
    }
}
