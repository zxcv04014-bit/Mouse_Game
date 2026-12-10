/// <summary>
/// True while a story cutscene plays (Medusa's entrance and escape): HUDs hide themselves so the shot is clean.
/// </summary>
public static class CutsceneUi
{
    public static bool Hidden => ForestTemple.MedusaGazeEncounter.CutsceneActive;
}
