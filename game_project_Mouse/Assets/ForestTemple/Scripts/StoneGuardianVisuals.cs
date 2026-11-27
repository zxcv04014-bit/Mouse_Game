namespace ForestTemple
{
    /// <summary>
    /// Stone guardian model variants (Tripo model, optimised in Blender, see ArtEdits/StoneGuardian).
    /// Prefabs are built by Tools > Forest Temple > Stone Guardians > 1. Build Prefabs
    /// into Assets/ForestTemple/Resources/StoneGuardians/ and put on the plaza guardians by
    /// Tools > Forest Temple > Stone Guardians > 2. Apply To Plaza Guardians.
    /// </summary>
    public static class StoneGuardianVisuals
    {
        /// <summary>Normal = 2.2 m (~16k tris). Mid = 3.2 m (~33k tris), tail stretched straight back.</summary>
        public enum Kind { Normal, Mid }

        public const string ModelChildName = "Stone Guardian Model";
        public const string NormalResource = "StoneGuardians/StoneGuardian_Normal";
        public const string MidResource = "StoneGuardians/StoneGuardian_Mid";

        /// <summary>Part names inside the model. Underlay is the bare stone under the armour/eyes/crystal and stays on.</summary>
        public const string ArmorChest = "Armor_Chest", ArmorShoulderL = "Armor_Shoulder_L", ArmorShoulderR = "Armor_Shoulder_R";
        public const string EyeL = "Eye_L", EyeR = "Eye_R", Crystal = "Crystal", Underlay = "Underlay";
    }
}
