using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ForestTemple
{
    /// <summary>
    /// Battle bridge plaza puzzle (replaces the stone guardian fight). The six broken pillars around the medallion each get
    /// a turning stone head that shoots a red laser. Hitting the stone button with a hammer rolls a random target shape,
    /// drawn as a small glowing map on the medallion (dots = pillars). Pressing E next to a pillar turns its head to aim at
    /// the next pillar. A laser that lies on one of the shape's lines turns gold and lights that line on the map. When every
    /// laser lies on the shape and every line of the shape is lit, the plaza is cleared (ForestGuardianArena opens the
    /// temple door). The server owns the aims and the shape; every client builds the heads, lasers and map itself.
    /// </summary>
    [DisallowMultipleComponent, RequireComponent(typeof(ForestGuardianArena))]
    public sealed class ForestLaserStatues : NetworkBehaviour
    {
        private const int Count = 6;

        // Shapes on the pillars in ring order (sorted by angle around the centre). Each pair is one line.
        private static readonly string[] ShapeNames = { "육각형", "두 삼각형 별", "별표", "창문", "바람개비" };
        private static readonly int[][] ShapeEdges =
        {
            new[] { 0,1, 1,2, 2,3, 3,4, 4,5, 5,0 },
            new[] { 0,2, 2,4, 4,0, 1,3, 3,5, 5,1 },
            new[] { 0,3, 1,4, 2,5 },
            new[] { 0,1, 1,3, 3,4, 4,0, 2,5 },
            new[] { 0,2, 2,4, 4,0, 1,4, 3,0, 5,2 },
        };

        [Header("Pillars (children of 'Plaza Cover' named 'Broken Pillar ...')")]
        [SerializeField] private string pillarGroup = "Plaza Cover";
        [SerializeField, Tooltip("Starting aim of each pillar (index into the other pillars, clockwise).")] private int[] startAims = { 2, 0, 3, 1, 4, 2 };

        [Header("Lasers")]
        [SerializeField] private Color laserColor = new Color(1f, .12f, .08f);
        [SerializeField] private Color matchColor = new Color(1f, .78f, .25f);
        [SerializeField, Min(.01f)] private float laserWidth = .1f;
        [SerializeField, Min(.1f)] private float hitRadius = .75f;
        [SerializeField, Min(10f)] private float turnSpeed = 160f;

        [Header("Button and shape map")]
        [SerializeField, Min(.5f), Tooltip("Button distance from the centre, toward the zone 4 entrance.")] private float buttonOffset = 2.6f;
        [SerializeField, Min(.3f), Tooltip("Radius of the shape map drawn on the medallion.")] private float mapRadius = 1.25f;
        [SerializeField] private Color mapIdleColor = new Color(.45f, .8f, 1f);

        [Header("Interaction")]
        [SerializeField, Min(.5f)] private float reach = 2.3f;

        [Header("Sounds (every client)")]
        [SerializeField] private AudioClip turnSound;
        [SerializeField, Range(0f, 1f)] private float turnVolume = .6f;
        [SerializeField] private AudioClip solvedSound;
        [SerializeField, Range(0f, 1f)] private float solvedVolume = .9f;
        [SerializeField] private AudioClip buttonSound;
        [SerializeField, Range(0f, 1f)] private float buttonVolume = .8f;

        private readonly NetworkVariable<int> packedAims = new NetworkVariable<int>();
        private readonly NetworkVariable<int> shape = new NetworkVariable<int>(-1);
        private readonly NetworkVariable<bool> solved = new NetworkVariable<bool>();

        private ForestGuardianArena arena;
        private Vector3 center, forward;
        private readonly Vector3[] bases = new Vector3[Count];
        private readonly int[][] aimOrder = new int[Count][];   // other pillars, clockwise from the centre direction
        private readonly float[] shownYaw = new float[Count];
        private readonly Transform[] heads = new Transform[Count];
        private readonly LineRenderer[] lasers = new LineRenderer[Count];
        private float beamHeight = 1.9f, solvedFlash, buttonFlash;
        private Transform buttonTop;
        private Vector3 buttonTopRest;
        private Transform mapRoot;
        private float mapY;
        private readonly List<LineRenderer> mapLines = new List<LineRenderer>();
        private readonly List<Vector2Int> mapEdges = new List<Vector2Int>();
        private Renderer[] mapDots;
        private Material glowMat;
        private int builtShape = -2;
        private bool built;

        private NetworkMousePlayer local;
        private float nextScan;
        private int nearPillar = -1;
        private GUIStyle promptStyle, statusStyle;
        private readonly ForestKeyPrompt keyPrompt = new ForestKeyPrompt();
        private readonly bool[] matchScratch = new bool[Count];

        private int AimOf(int i) => (packedAims.Value >> (i * 3)) & 7;
        private int TargetOf(int i) => aimOrder[i][AimOf(i) % (Count - 1)];

        private void Awake() => arena = GetComponent<ForestGuardianArena>();
        private void Start() => Build();

        public override void OnNetworkSpawn()
        {
            Build();
            if (IsServer)
            {
                int packed = 0;
                for (int i = 0; i < Count; i++)
                {
                    int a = startAims != null && i < startAims.Length ? startAims[i] : 0;
                    packed |= (((a % (Count - 1)) + (Count - 1)) % (Count - 1)) << (i * 3);
                }
                packedAims.Value = packed;
                shape.Value = -1;
                solved.Value = false;
            }
            packedAims.OnValueChanged += OnAimsChanged;
            solved.OnValueChanged += OnSolvedChanged;
            shape.OnValueChanged += OnShapeChanged;
            if (built) for (int i = 0; i < Count; i++) shownYaw[i] = YawTo(i, TargetOf(i));
        }

        public override void OnNetworkDespawn()
        {
            packedAims.OnValueChanged -= OnAimsChanged;
            solved.OnValueChanged -= OnSolvedChanged;
            shape.OnValueChanged -= OnShapeChanged;
        }

        private float YawTo(int from, int to)
        {
            Vector3 d = bases[to] - bases[from]; d.y = 0f;
            return Quaternion.LookRotation(d, Vector3.up).eulerAngles.y;
        }

        private void Build()
        {
            if (built || !arena || !arena.Center) return;
            var group = transform.Find(pillarGroup);
            if (!group) { Debug.LogWarning($"{name}: no '{pillarGroup}' child; the laser puzzle needs the broken pillars.", this); return; }
            var pillars = new List<Transform>();
            foreach (Transform child in group) if (child.name.StartsWith("Broken Pillar")) pillars.Add(child);
            if (pillars.Count != Count) { Debug.LogWarning($"{name}: expected {Count} broken pillars, found {pillars.Count}.", this); return; }
            built = true;
            center = arena.Center.position;
            forward = Vector3.ProjectOnPlane(arena.Center.forward, Vector3.up).normalized;
            if (forward.sqrMagnitude < .01f) forward = Vector3.forward;
            // Ring order: clockwise seen from above, starting at the temple side.
            pillars.Sort((a, b) => Angle(a.position).CompareTo(Angle(b.position)));

            glowMat = CerberusBoss.CerberusFireRing.CreateAdditiveMaterial();
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            var stone = new Material(shader) { name = "Laser head stone" };
            stone.SetColor("_BaseColor", new Color(.62f, .5f, .36f));
            var gem = new Material(shader) { name = "Laser head gem" };
            gem.SetColor("_BaseColor", laserColor); gem.EnableKeyword("_EMISSION"); gem.SetColor("_EmissionColor", laserColor * 3f);

            var root = new GameObject("Laser pillars").transform;
            root.SetParent(transform, true);
            for (int i = 0; i < Count; i++)
            {
                var renderers = pillars[i].GetComponentsInChildren<Renderer>();
                Bounds b = renderers.Length > 0 ? renderers[0].bounds : new Bounds(pillars[i].position, Vector3.one);
                foreach (var r in renderers) b.Encapsulate(r.bounds);
                bases[i] = new Vector3(b.center.x, center.y, b.center.z);
                float top = b.max.y;

                var head = new GameObject("Laser head " + (i + 1)).transform;
                head.SetParent(root, false);
                head.position = new Vector3(b.center.x, top, b.center.z);
                Part(PrimitiveType.Cylinder, head, "Turntable", new Vector3(0f, .06f, 0f), Vector3.zero, new Vector3(.9f, .06f, .9f), stone);
                Part(PrimitiveType.Cube, head, "Head", new Vector3(0f, .32f, 0f), Vector3.zero, new Vector3(.55f, .45f, .55f), stone);
                Part(PrimitiveType.Cube, head, "Snout", new Vector3(0f, .3f, .38f), Vector3.zero, new Vector3(.32f, .26f, .3f), stone);
                Part(PrimitiveType.Sphere, head, "Eye gem", new Vector3(0f, .32f, .55f), Vector3.zero, new Vector3(.17f, .17f, .1f), gem);
                heads[i] = head;
                beamHeight = top + .32f - center.y;

                var laser = new GameObject("Laser").AddComponent<LineRenderer>();
                laser.transform.SetParent(head, false);
                laser.useWorldSpace = true; laser.positionCount = 2; laser.numCapVertices = 4;
                laser.widthMultiplier = laserWidth; laser.sharedMaterial = glowMat;
                laser.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; laser.receiveShadows = false;
                lasers[i] = laser;
            }
            for (int i = 0; i < Count; i++)
            {
                var others = new List<int>();
                for (int j = 0; j < Count; j++) if (j != i) others.Add(j);
                float centreYaw = Quaternion.LookRotation(center - bases[i], Vector3.up).eulerAngles.y;
                int self = i;
                others.Sort((a, b) => Mathf.Repeat(YawTo(self, a) - centreYaw + 180f, 360f).CompareTo(Mathf.Repeat(YawTo(self, b) - centreYaw + 180f, 360f)));
                aimOrder[i] = others.ToArray();
            }

            // The stone button, on the zone 4 side of the medallion.
            Vector3 buttonPos = center - forward * buttonOffset;
            if (Physics.Raycast(buttonPos + Vector3.up * 3f, Vector3.down, out var hit, 6f, ~0, QueryTriggerInteraction.Ignore)) buttonPos.y = hit.point.y;
            var button = new GameObject("Shape button").transform;
            button.SetParent(root, false);
            button.position = buttonPos;
            var drum = Part(PrimitiveType.Cylinder, button, "Drum", new Vector3(0f, .25f, 0f), Vector3.zero, new Vector3(.9f, .25f, .9f), stone, true);
            drum.gameObject.AddComponent<ForestShapeButton>().Puzzle = this;
            var capMat = new Material(shader) { name = "Shape button cap" };
            capMat.SetColor("_BaseColor", new Color(.9f, .62f, .2f)); capMat.EnableKeyword("_EMISSION"); capMat.SetColor("_EmissionColor", new Color(.9f, .5f, .1f) * .6f);
            var cap = Part(PrimitiveType.Cylinder, button, "Cap", new Vector3(0f, .56f, 0f), Vector3.zero, new Vector3(.6f, .07f, .6f), capMat, true);
            cap.gameObject.AddComponent<ForestShapeButton>().Puzzle = this;
            buttonTop = cap.transform; buttonTopRest = cap.transform.localPosition;

            mapRoot = new GameObject("Shape map").transform;
            mapRoot.SetParent(root, false);
            // A dark round slate on the medallion to draw the shape on.
            mapY = center.y;
            if (Physics.Raycast(center + Vector3.up * 3f, Vector3.down, out var medallion, 6f, ~0, QueryTriggerInteraction.Ignore)) mapY = medallion.point.y;
            var slateMat = new Material(shader) { name = "Shape slate" };
            slateMat.SetColor("_BaseColor", new Color(.16f, .12f, .1f));
            var slate = Part(PrimitiveType.Cylinder, mapRoot, "Shape slate", Vector3.zero, Vector3.zero, new Vector3((mapRadius + .35f) * 2f, .02f, (mapRadius + .35f) * 2f), slateMat);
            slate.position = new Vector3(center.x, mapY + .02f, center.z);
            mapY += .045f;
            mapDots = new Renderer[Count];
            var dotMat = new Material(Shader.Find("Sprites/Default")) { name = "Shape map dot" };
            for (int i = 0; i < Count; i++)
            {
                var dot = Part(PrimitiveType.Cylinder, mapRoot, "Pillar dot " + (i + 1), Vector3.zero, Vector3.zero, new Vector3(.16f, .005f, .16f), dotMat);
                dot.transform.position = MapPoint(i) + Vector3.up * .01f;
                mapDots[i] = dot.GetComponent<Renderer>();
            }
            for (int i = 0; i < Count; i++) shownYaw[i] = IsSpawned ? YawTo(i, TargetOf(i)) : YawTo(i, aimOrder[i][0]);
        }

        private float Angle(Vector3 p)
        {
            Vector3 d = Vector3.ProjectOnPlane(p - arena.Center.position, Vector3.up);
            return Mathf.Repeat(Vector3.SignedAngle(Vector3.ProjectOnPlane(arena.Center.forward, Vector3.up), d, Vector3.up), 360f);
        }

        private Vector3 MapPoint(int i)
        {
            Vector3 d = bases[i] - center; d.y = 0f;
            float far = 0f;
            for (int j = 0; j < Count; j++) { Vector3 e = bases[j] - center; e.y = 0f; far = Mathf.Max(far, e.magnitude); }
            Vector3 p = center + d * (mapRadius / Mathf.Max(.1f, far));
            p.y = mapY;
            return p;
        }

        private static Transform Part(PrimitiveType type, Transform parent, string partName, Vector3 localPosition, Vector3 euler, Vector3 scale, Material material, bool keepCollider = false)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = partName;
            if (!keepCollider && go.TryGetComponent<Collider>(out var collider)) Destroy(collider);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPosition;
            go.transform.localRotation = Quaternion.Euler(euler);
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = material;
            return go.transform;
        }

        // Which pillar a laser from pillar i at this yaw reaches (-1: none) and how long it is.
        private int Trace(int i, float yaw, out float length)
        {
            Vector3 d = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
            int best = -1; length = 16f;
            for (int j = 0; j < Count; j++)
            {
                if (j == i) continue;
                Vector3 v = bases[j] - bases[i]; v.y = 0f;
                float t = Vector3.Dot(v, d);
                if (t <= 0f || t >= length) continue;
                if ((v - d * t).magnitude > hitRadius) continue;
                best = j; length = t - .3f;
            }
            return best;
        }

        private static bool ShapeHas(int s, int a, int b)
        {
            if (s < 0) return false;
            var e = ShapeEdges[s];
            for (int k = 0; k < e.Length; k += 2)
                if (e[k] == a && e[k + 1] == b || e[k] == b && e[k + 1] == a) return true;
            return false;
        }

        // Server and client: is the shape made? matches[i] = laser i lies on a line of the shape.
        private bool Evaluate(int s, bool useShown, bool[] matches, bool[] edgeLit)
        {
            for (int i = 0; i < Count; i++)
            {
                int j = Trace(i, useShown ? shownYaw[i] : YawTo(i, TargetOf(i)), out _);
                matches[i] = j >= 0 && ShapeHas(s, i, j);
            }
            if (s < 0) return false;
            var e = ShapeEdges[s];
            bool all = true;
            for (int k = 0; k < e.Length; k += 2)
            {
                int a = e[k], b = e[k + 1];
                bool lit = matches[a] && Trace(a, useShown ? shownYaw[a] : YawTo(a, TargetOf(a)), out _) == b
                        || matches[b] && Trace(b, useShown ? shownYaw[b] : YawTo(b, TargetOf(b)), out _) == a;
                if (edgeLit != null) edgeLit[k / 2] = lit;
                all &= lit;
            }
            for (int i = 0; i < Count; i++) all &= matches[i];
            return all;
        }

        /// <summary>Server: a hammer hit on the button. Rolls a shape that is not already made by the current aims.</summary>
        public bool ServerPressButton(NetworkMousePlayer player)
        {
            if (!IsServer || !IsSpawned || !built || solved.Value) return false;
            var choices = new List<int>();
            for (int s = 0; s < ShapeEdges.Length; s++)
                if (s != shape.Value && !Evaluate(s, false, matchScratch, null)) choices.Add(s);
            if (choices.Count == 0) return false;
            shape.Value = choices[Random.Range(0, choices.Count)];
            ButtonPressedRpc();
            return true;
        }

        [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
        private void ButtonPressedRpc()
        {
            buttonFlash = 1f;
            if (buttonSound && buttonTop) GameSfx.PlayAt(buttonSound, buttonTop.position, buttonVolume, 1f, 3f, 30f);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void TurnRpc(int index, RpcParams rpc = default)
        {
            if (solved.Value || index < 0 || index >= Count || !built) return;
            if (!NetworkManager.ConnectedClients.TryGetValue(rpc.Receive.SenderClientId, out var client) || !client.PlayerObject) return;
            Vector3 offset = client.PlayerObject.transform.position - bases[index]; offset.y = 0f;
            if (offset.magnitude > reach + 1f) return;
            int aim = (AimOf(index) + 1) % (Count - 1);
            packedAims.Value = (packedAims.Value & ~(7 << (index * 3))) | (aim << (index * 3));
            if (shape.Value >= 0 && Evaluate(shape.Value, false, matchScratch, null))
            {
                solved.Value = true;
                arena.ForceClearOnServer();
            }
        }

        private void OnAimsChanged(int previous, int current)
        {
            for (int i = 0; i < Count; i++)
                if (((previous >> (i * 3)) & 7) != ((current >> (i * 3)) & 7) && turnSound && heads[i])
                    GameSfx.PlayAt(turnSound, heads[i].position, turnVolume, Random.Range(.92f, 1.08f), 2f, 25f);
        }

        private void OnSolvedChanged(bool previous, bool current)
        {
            if (!current || previous) return;
            solvedFlash = 1f;
            if (solvedSound) GameSfx.PlayAt(solvedSound, center, solvedVolume, 1f, 5f, 45f);
        }

        private void OnShapeChanged(int previous, int current) => builtShape = -2; // redraw the map

        private void RebuildMap(int s)
        {
            builtShape = s;
            foreach (var line in mapLines) if (line) Destroy(line.gameObject);
            mapLines.Clear(); mapEdges.Clear();
            if (s < 0) return;
            var e = ShapeEdges[s];
            for (int k = 0; k < e.Length; k += 2)
            {
                var line = new GameObject("Shape line").AddComponent<LineRenderer>();
                line.transform.SetParent(mapRoot, false);
                line.useWorldSpace = true; line.positionCount = 2; line.numCapVertices = 3;
                line.alignment = LineAlignment.TransformZ;
                line.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
                line.widthMultiplier = .07f; line.sharedMaterial = glowMat;
                line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; line.receiveShadows = false;
                line.SetPosition(0, MapPoint(e[k])); line.SetPosition(1, MapPoint(e[k + 1]));
                mapLines.Add(line); mapEdges.Add(new Vector2Int(e[k], e[k + 1]));
            }
        }

        private readonly bool[] edgeScratch = new bool[Count];

        private void Update()
        {
            if (!built || !IsSpawned) return;
            if (builtShape != shape.Value) RebuildMap(shape.Value);
            bool done = solved.Value;
            for (int i = 0; i < Count; i++)
            {
                shownYaw[i] = Mathf.MoveTowardsAngle(shownYaw[i], YawTo(i, TargetOf(i)), turnSpeed * Time.deltaTime);
                heads[i].rotation = Quaternion.Euler(0f, shownYaw[i], 0f);
            }
            bool made = Evaluate(shape.Value, true, matchScratch, edgeScratch);
            for (int i = 0; i < Count; i++)
            {
                Trace(i, shownYaw[i], out float length);
                Vector3 dir = heads[i].forward;
                Vector3 from = heads[i].position + Vector3.up * .32f + dir * .58f;
                if (Physics.Raycast(from, dir, out var block, length, ~0, QueryTriggerInteraction.Ignore)
                    && !block.collider.transform.IsChildOf(transform))
                    length = block.distance;
                lasers[i].SetPosition(0, from);
                lasers[i].SetPosition(1, from + dir * Mathf.Max(.1f, length - .5f));
                float flicker = .85f + .15f * Mathf.Sin(Time.time * 37f + i * 2.1f);
                Color c = (done || matchScratch[i] ? matchColor * 2.2f : laserColor * 1.8f) * flicker;
                c.a = 1f;
                lasers[i].startColor = lasers[i].endColor = c;
            }

            solvedFlash = Mathf.MoveTowards(solvedFlash, 0f, Time.deltaTime * .5f);
            buttonFlash = Mathf.MoveTowards(buttonFlash, 0f, Time.deltaTime * 2.5f);
            if (buttonTop) buttonTop.localPosition = buttonTopRest - Vector3.up * (.08f * buttonFlash);
            float pulse = .75f + .25f * Mathf.Sin(Time.time * 3f);
            for (int k = 0; k < mapLines.Count; k++)
            {
                bool lit = done || k < edgeScratch.Length && edgeScratch[k];
                Color c = lit ? matchColor * (2f + 2.5f * solvedFlash) : mapIdleColor * (1.2f * pulse + 2f * buttonFlash);
                c.a = 1f;
                mapLines[k].startColor = mapLines[k].endColor = c;
            }
            for (int i = 0; i < Count; i++)
            {
                Color c = matchScratch[i] || done ? matchColor : new Color(.35f, .22f, .12f, .9f);
                mapDots[i].material.color = c;
            }
            UpdateInput(done);
        }

        private void UpdateInput(bool done)
        {
            nearPillar = -1;
            if (!local || !local.IsOwner || !local.IsSpawned)
            {
                if (Time.unscaledTime < nextScan) return;
                nextScan = Time.unscaledTime + 1f;
                local = null;
                foreach (var p in FindObjectsByType<NetworkMousePlayer>(FindObjectsSortMode.None))
                    if (p.IsSpawned && p.IsOwner) { local = p; break; }
                if (!local) return;
            }
            if (done) return;
            float best = reach;
            for (int i = 0; i < Count; i++)
            {
                Vector3 d = local.transform.position - bases[i];
                if (Mathf.Abs(d.y) > 2.5f) continue;
                d.y = 0f;
                if (d.magnitude < best) { best = d.magnitude; nearPillar = i; }
            }
            var kb = Keyboard.current;
            if (nearPillar >= 0 && kb != null && kb.eKey.wasPressedThisFrame && !MouseRoomMenuView.CapturesGameplayInput)
                TurnRpc(nearPillar);
        }

        private void OnGUI()
        {
            if (Event.current.type != EventType.Repaint) return;
            if (!built || !IsSpawned || !local || MouseSceneTransition.IsTransitioning || MouseRoomMenuView.CapturesGameplayInput || !Application.isFocused)
            { keyPrompt.Draw(false, "E", ""); return; }
            promptStyle ??= new GUIStyle { font = MouseUiFont.Shared, alignment = TextAnchor.MiddleCenter, fontSize = 18,
                normal = { textColor = new Color(1f, .90f, .68f) } };
            statusStyle ??= new GUIStyle(promptStyle) { fontStyle = FontStyle.Bold, fontSize = 20 };
            Vector3 d = local.transform.position - center;
            bool inPlaza = Mathf.Abs(d.y) < 4f && new Vector2(d.x, d.z).magnitude <= (arena ? arena.Radius : 10f) + 1f;
            keyPrompt.Draw(inPlaza && !solved.Value && nearPillar >= 0, "E", "돌기둥 돌리기");
            // No instruction lines on the bridge: the shape map on the medallion and the [E] prompt are the guide.
        }

        private static void Shadowed(Rect r, string text, GUIStyle style)
        {
            GUI.color = new Color(0f, 0f, 0f, .65f);
            GUI.Label(new Rect(r.x + 2f, r.y + 2f, r.width, r.height), text, style);
            GUI.color = Color.white;
            GUI.Label(r, text, style);
        }
    }
}
