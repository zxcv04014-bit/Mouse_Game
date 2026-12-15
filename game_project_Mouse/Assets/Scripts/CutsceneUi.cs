using System.Collections.Generic;

/// <summary>
/// True while a story cutscene plays (Medusa's entrance and escape, Cerberus's entrance, the ending): HUDs, prompts
/// and markers hide themselves so the shot is clean. Cutscenes call <see cref="Hide"/> with themselves as the key.
/// </summary>
public static class CutsceneUi
{
    private static readonly HashSet<UnityEngine.Object> hiders = new HashSet<UnityEngine.Object>();

    public static void Hide(UnityEngine.Object who, bool hide)
    {
        if (!who) return;
        if (hide) hiders.Add(who); else hiders.Remove(who);
    }

    public static bool Hidden
    {
        get
        {
            if (ForestTemple.MedusaGazeEncounter.CutsceneActive) return true;
            if (hiders.Count == 0) return false;
            hiders.RemoveWhere(h => !h);   // a cutscene destroyed with its scene
            return hiders.Count > 0;
        }
    }
}
