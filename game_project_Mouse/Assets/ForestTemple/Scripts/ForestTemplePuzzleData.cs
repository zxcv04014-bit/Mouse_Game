using UnityEngine;

namespace ForestTemple
{
    /// <summary>
    /// Puzzle data carried over from Blender custom properties (q1_* / q2_* / q3_* / q4_* / bb_* battle bridge = quest 5).
    /// Filled in automatically on import by ForestTempleImport.cs.
    /// </summary>
    public class ForestTemplePuzzleData : MonoBehaviour
    {
        [Tooltip("Which quest area this object belongs to (1, 2, ...)")]
        public int quest;
        [Tooltip("button / flower / indicator / gate_door_leaf / number_plaque / floor_tile / slot / pressure_plate / lever / lever_base / stump / dais / orb_pedestal / orb / battle_marker / warning_sign")]
        public string role;

        [Header("Quest 1 - colour/shape buttons")]
        [Tooltip("Purple / Red / Yellow / Blue")]
        public string color;
        [Tooltip("Diamond / Circle / Square / Triangle")]
        public string shape;
        [Tooltip("Button: position in the correct press order (1-4)")]
        public int correctOrder;
        [Tooltip("Flower: position on the hint wall, left to right (1-4)")]
        public int hintOrder;
        [Tooltip("Indicator light above the gate (1-4)")]
        public int indicatorIndex;

        [Header("Quest 2 - mural tiles")]
        [Tooltip("Floor tile: which picture piece this is (1-6)")]
        public int pieceId;
        [Tooltip("Floor tile: short name of the picture on it")]
        public string piece;
        [Tooltip("Floor tile: the wall slot it belongs in (1-6, top row 1-3 left to right, bottom row 4-6)")]
        public int correctSlot;
        [Tooltip("Wall slot: index 1-6 (top row 1-3 left to right, bottom row 4-6)")]
        public int slotIndex;

        [Header("Quest 3 - pressure plate + levers")]
        [Tooltip("Pressure plate id (pivot = bottom centre of the plate)")]
        public int plateId;
        [Tooltip("How far the plate sinks when pressed (m)")]
        public float pressDepth;
        [Tooltip("Lever id: 1 = blue (left), 2 = red (right). Colour is in the color field")]
        public int leverId;
        [Tooltip("Lever handle rotation axis in Blender local space (X). Pivot = hinge")]
        public string leverAxis;
        [Tooltip("Handle angle in degrees when OFF (as imported)")]
        public float offAngle;
        [Tooltip("Handle angle in degrees when ON")]
        public float onAngle;

        [Header("Quest 4 - hollow stumps + red orbs")]
        [Tooltip("Stump id 1-4 (1 back-left, 2 back-right, 3 front-left, 4 front-right)")]
        public int stumpId;
        [Tooltip("BL / BR / FL / FR")]
        public string stumpPos;
        [Tooltip("Blender Z angle of the tunnel axis in degrees (tunnel is open at both ends)")]
        public float facingDeg;
        [Tooltip("Orb / pedestal id 1-3, left to right")]
        public int orbId;

        [Header("Battle bridge (quest = 5)")]
        [Tooltip("Gold circle on the deck: 1 = near the start, 2 = near the end (battle trigger / spawn point)")]
        public int markerId;

        [Header("Shared")]
        [Tooltip("Gate door leaf hinge side: L or R (pivot is on the hinge)")]
        public string hinge;
        [Tooltip("Section number plaque")]
        public int sectionNumber;
    }
}
