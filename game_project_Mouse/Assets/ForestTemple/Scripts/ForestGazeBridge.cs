using Unity.Netcode;
using UnityEngine;

namespace ForestTemple
{
    // Battle bridge between zone 4 and the Medusa temple: the "gaze bridge".
    // - Stepping onto medallion 1 wakes the serpent statue at the far end; a short bee ambush follows.
    // - Then the statue sweeps a band of petrifying gaze left and right down the bridge (on/off cycle with a warning glow).
    //   A mouse that stays in the band turns to stone (NetworkMousePlayer.ServerPetrify).
    // - Cover: pillars and other scenery block the gaze. A mouse blocking with its shield toward the statue is safe,
    //   and so is a teammate standing close behind it.
    // - Bow: hitting an eye crystal on the arches makes the statue close its eyes for a few seconds.
    // - Hammer: breaks the rubble piles that block the deck, and knocks stone teammates free (MouseMeleeCombat).
    // - Reaching the finish line under the statue switches it off for good.
    // The server decides everything; clients only animate from the synced state.
    [DisallowMultipleComponent, RequireComponent(typeof(NetworkObject))]
    public sealed class ForestGazeBridge : NetworkBehaviour
    {
        private enum Phase : byte { Dormant, Ambush, Gaze, Done }

        [Header("Layout")]
        [SerializeField, Tooltip("On medallion 1, forward = toward the statue. Players within startRadius wake the statue.")]
        private Transform start;
        [SerializeField, Min(.5f)] private float startRadius = 2.6f;
        [SerializeField, Tooltip("Forward = toward the temple. Crossing this plane switches the statue off.")]
        private Transform finishLine;
        [SerializeField, Tooltip("Where mice who crack free on their own are sent back to.")]
        private Transform returnPoint;
        [SerializeField, Min(5f), Tooltip("Bridge length behind the start that still counts as 'on the bridge'.")]
        private float bridgeBehindStart = 16f;
        [SerializeField, Min(3f)] private float bridgeHalfWidth = 5f;

        [Header("Statue")]
        [SerializeField, Tooltip("Eye point. Forward = centre of the sweep (down the bridge toward the start).")]
        private Transform eye;
        [SerializeField, Tooltip("Rotated (yaw) to show the beam; the beam renderer is its child.")]
        private Transform beamPivot;
        [SerializeField, Tooltip("Gaze visuals (stripe on the deck and the ray from the eyes), children of beamPivot.")]
        private Renderer[] beams;
        [SerializeField] private Renderer[] eyeRenderers;
        [SerializeField] private Light eyeLight;
        [SerializeField] private Collider[] statueColliders;

        [Header("Gaze")]
        [SerializeField, Range(1f, 40f)] private float sweepHalfAngle = 8f;
        [SerializeField, Min(.5f), Tooltip("Seconds for one full left-right-left sweep.")]
        private float sweepPeriod = 9f;
        [SerializeField, Min(.5f)] private float gazeOnSeconds = 9f;
        [SerializeField, Min(.2f)] private float gazeOffSeconds = 2.6f;
        [SerializeField, Min(0f), Tooltip("The last part of the off time, where the eyes glow before the gaze returns.")]
        private float warningSeconds = .8f;
        [SerializeField, Min(.2f), Tooltip("Width of the gaze band (m). Constant along the bridge.")]
        private float beamWidth = 2.2f;
        [SerializeField, Min(5f), Tooltip("How far down the bridge the gaze reaches from the eye (m).")] private float beamLength = 39f;
        [SerializeField, Min(.05f), Tooltip("Continuous seconds in the gaze before turning to stone.")]
        private float exposureToPetrify = .25f;
        [SerializeField, Min(1f)] private float petrifySeconds = 12f;

        [Header("Shield")]
        [SerializeField, Range(10f, 90f)] private float shieldFacingAngle = 75f;
        [SerializeField, Min(.2f), Tooltip("Half width of the safe shadow behind a blocking shield (m).")]
        private float shieldShadowHalfWidth = .85f;
        [SerializeField, Min(.5f), Tooltip("How far behind a shield the safe shadow reaches (m).")]
        private float shieldShadowLength = 3.2f;

        [Header("Eye crystals (bow)")]
        [SerializeField] private Renderer[] crystals;
        [SerializeField, Min(.5f)] private float eyesClosedSeconds = 4f;
        [SerializeField, Min(0f)] private float crystalCooldown = 10f;

        [Header("Rubble (hammer)")]
        [SerializeField] private GameObject[] rubble;
        [SerializeField, Min(1)] private int hammerHitsPerRubble = 2;

        [Header("Ambush")]
        [SerializeField] private ForestFlowerBee[] bees;
        [SerializeField] private Transform beeLaunch;
        [SerializeField, Min(5f)] private float ambushTimeout = 30f;
        [SerializeField, Min(1f), Tooltip("With nobody on the bridge for this long, the statue goes back to sleep.")]
        private float resetWhenEmptySeconds = 8f;

        [Header("Look")]
        [SerializeField] private Color eyeColor = new Color(1f, .22f, .1f);
        [SerializeField, Min(0f)] private float eyeGlow = 6f;
        [SerializeField] private Color crystalColor = new Color(.35f, .95f, 1f);
        [SerializeField, Min(0f)] private float crystalGlow = 1.6f;

        private readonly NetworkVariable<byte> phase = new NetworkVariable<byte>();
        private readonly NetworkVariable<double> gazeEpoch = new NetworkVariable<double>();
        private readonly NetworkVariable<double> eyesClosedUntil = new NetworkVariable<double>();
        private readonly NetworkVariable<int> brokenRubble = new NetworkVariable<int>();
        private NetworkList<double> crystalReadyAt;

        private double ambushEnds, emptySince = -1;
        private int[] rubbleHits;
        private readonly System.Collections.Generic.Dictionary<ulong, float> exposure = new System.Collections.Generic.Dictionary<ulong, float>();
        private readonly RaycastHit[] rayHits = new RaycastHit[32];
        private Material[] beamMaterials;
        private Color[] beamBases;
        private Material[] eyeMaterials, crystalMaterials;
        private float shownEyes = -1f;
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor"), EmissionId = Shader.PropertyToID("_EmissionColor");

        private double Now => NetworkManager ? NetworkManager.ServerTime.Time : 0d;
        private Phase Current => (Phase)phase.Value;

        private void Awake()
        {
            crystalReadyAt = new NetworkList<double>();
            rubbleHits = new int[rubble != null ? rubble.Length : 0];
            beamMaterials = new Material[beams != null ? beams.Length : 0];
            beamBases = new Color[beamMaterials.Length];
            for (int i = 0; i < beamMaterials.Length; i++)
            {
                if (!beams[i]) continue;
                beamMaterials[i] = beams[i].material;
                beamBases[i] = beamMaterials[i].HasProperty(BaseColorId) ? beamMaterials[i].GetColor(BaseColorId) : Color.red;
            }
            eyeMaterials = new Material[eyeRenderers != null ? eyeRenderers.Length : 0];
            for (int i = 0; i < eyeMaterials.Length; i++) if (eyeRenderers[i]) eyeMaterials[i] = eyeRenderers[i].material;
            crystalMaterials = new Material[crystals != null ? crystals.Length : 0];
            for (int i = 0; i < crystalMaterials.Length; i++) if (crystals[i]) crystalMaterials[i] = crystals[i].material;
        }

        public override void OnNetworkSpawn()
        {
            brokenRubble.OnValueChanged += RubbleChanged;
            if (IsServer)
            {
                crystalReadyAt.Clear();
                for (int i = 0; i < crystalMaterials.Length; i++) crystalReadyAt.Add(0d);
                phase.Value = (byte)Phase.Dormant;
                brokenRubble.Value = 0;
                eyesClosedUntil.Value = 0d;
            }
            ApplyRubble();
        }

        public override void OnNetworkDespawn() => brokenRubble.OnValueChanged -= RubbleChanged;

        private void RubbleChanged(int previous, int current) => ApplyRubble();

        private void ApplyRubble()
        {
            if (rubble == null) return;
            for (int i = 0; i < rubble.Length; i++)
                if (rubble[i]) rubble[i].SetActive((brokenRubble.Value & (1 << i)) == 0);
        }

        // ---------- Hits (server) ----------

        public bool TryCrystal(int index, NetworkMousePlayer player)
        {
            if (!IsSpawned || !IsServer || Current != Phase.Gaze || index < 0 || index >= crystalReadyAt.Count) return false;
            if (!player || !player.IsAlive || Now < crystalReadyAt[index]) return false;
            crystalReadyAt[index] = Now + crystalCooldown;
            eyesClosedUntil.Value = System.Math.Max(eyesClosedUntil.Value, Now + eyesClosedSeconds);
            exposure.Clear();
            return true;
        }

        public bool TryRubble(int index, NetworkMousePlayer player)
        {
            if (!IsSpawned || !IsServer || rubble == null || index < 0 || index >= rubble.Length) return false;
            if (!player || !player.IsAlive || (brokenRubble.Value & (1 << index)) != 0) return false;
            if (++rubbleHits[index] >= hammerHitsPerRubble) brokenRubble.Value |= 1 << index;
            return true;
        }

        // ---------- Gaze timing (shared by server and clients) ----------

        private bool CycleOn(double time, out float warning)
        {
            warning = 0f;
            double cycle = gazeOnSeconds + gazeOffSeconds;
            double t = (time - gazeEpoch.Value) % cycle;
            if (t < 0) t += cycle;
            if (t < gazeOnSeconds) return true;
            double untilOn = cycle - t;
            if (untilOn <= warningSeconds) warning = 1f - (float)(untilOn / Mathf.Max(.01f, warningSeconds));
            return false;
        }

        private float SweepAngle(double time) =>
            sweepHalfAngle * Mathf.Sin((float)(((time - gazeEpoch.Value) % sweepPeriod) / sweepPeriod) * Mathf.PI * 2f);

        private bool GazeActive(double time, out float warning, out bool closed)
        {
            warning = 0f; closed = false;
            if (Current != Phase.Gaze) return false;
            if (time < eyesClosedUntil.Value) { closed = true; return false; }
            return CycleOn(time, out warning);
        }

        // ---------- Server loop ----------

        private void FixedUpdate()
        {
            if (!IsSpawned || !IsServer || !eye) return;
            double now = Now;
            bool anyOnBridge = false, anyAtStart = false, anyFinished = false;
            foreach (var client in NetworkManager.ConnectedClientsList)
            {
                if (!client.PlayerObject || !client.PlayerObject.TryGetComponent(out NetworkMousePlayer p) || !p.IsAlive) continue;
                Vector3 pos = p.transform.position;
                if (OnBridge(pos)) anyOnBridge = true;
                if (start && Vector3.ProjectOnPlane(pos - start.position, Vector3.up).magnitude <= startRadius && Mathf.Abs(pos.y - start.position.y) < 3f) anyAtStart = true;
                if (finishLine && Vector3.Dot(pos - finishLine.position, finishLine.forward) > 0f && OnBridgeSideways(pos)) anyFinished = true;
            }

            switch (Current)
            {
                case Phase.Dormant:
                    if (anyAtStart) BeginAmbush(now);
                    break;
                case Phase.Ambush:
                    if (AmbushCleared() || now >= ambushEnds) BeginGaze(now);
                    break;
                case Phase.Gaze:
                    if (anyFinished) { Finish(); return; }
                    UpdateGaze(now);
                    break;
            }

            if (Current == Phase.Ambush || Current == Phase.Gaze)
            {
                if (anyOnBridge) emptySince = -1;
                else if (emptySince < 0) emptySince = now;
                else if (now - emptySince >= resetWhenEmptySeconds) Sleep();
            }
        }

        private bool OnBridgeSideways(Vector3 pos)
        {
            if (!start) return true;
            Vector3 right = Vector3.Cross(Vector3.up, Flat(start.forward));
            return Mathf.Abs(Vector3.Dot(pos - start.position, right)) <= bridgeHalfWidth + 3f;
        }

        private bool OnBridge(Vector3 pos)
        {
            if (!start || !eye) return true;
            Vector3 forward = Flat(start.forward), right = Vector3.Cross(Vector3.up, forward);
            Vector3 rel = pos - start.position;
            float along = Vector3.Dot(rel, forward);
            float end = Vector3.Dot(eye.position - start.position, forward);
            return along >= -bridgeBehindStart && along <= end + 2f && Mathf.Abs(Vector3.Dot(rel, right)) <= bridgeHalfWidth
                && pos.y > start.position.y - 6f;
        }

        private void BeginAmbush(double now)
        {
            phase.Value = (byte)Phase.Ambush;
            ambushEnds = now + ambushTimeout;
            emptySince = -1;
            if (bees == null || bees.Length == 0) { BeginGaze(now); return; }
            Vector3 origin = beeLaunch ? beeLaunch.position : eye.position;
            Vector3 side = beeLaunch ? beeLaunch.right : Vector3.right;
            for (int i = 0; i < bees.Length; i++)
            {
                if (!bees[i]) continue;
                float offset = (i - (bees.Length - 1) * .5f) * .9f;
                bees[i].Launch(origin + side * offset, offset);
            }
        }

        private bool AmbushCleared()
        {
            if (bees == null) return true;
            bool any = false;
            foreach (var bee in bees)
            {
                if (!bee) continue;
                // A dead bee is recalled at once so its health reset does not bring it back.
                if (bee.TryGetComponent(out MouseHealth h) && h.IsDead) { bee.Recall(); continue; }
                if (bee.IsActive) any = true;
            }
            return !any;
        }

        private void BeginGaze(double now)
        {
            if (bees != null) foreach (var bee in bees) if (bee) bee.Recall();
            exposure.Clear();
            // Start with an off phase so the first sweep is announced by the warning glow.
            gazeEpoch.Value = now + gazeOffSeconds;
            eyesClosedUntil.Value = 0d;
            phase.Value = (byte)Phase.Gaze;
        }

        private void Sleep()
        {
            if (bees != null) foreach (var bee in bees) if (bee) bee.Recall();
            exposure.Clear();
            emptySince = -1;
            phase.Value = (byte)Phase.Dormant;
        }

        private void Finish()
        {
            if (bees != null) foreach (var bee in bees) if (bee) bee.Recall();
            exposure.Clear();
            phase.Value = (byte)Phase.Done;
        }

        private void UpdateGaze(double now)
        {
            if (!GazeActive(now, out _, out _)) { exposure.Clear(); return; }
            Vector3 eyePos = eye.position;
            Vector3 dir = Quaternion.AngleAxis(SweepAngle(now), Vector3.up) * Flat(eye.forward);
            Vector3 side = Vector3.Cross(Vector3.up, dir);
            var players = NetworkManager.ConnectedClientsList;
            foreach (var client in players)
            {
                if (!client.PlayerObject || !client.PlayerObject.TryGetComponent(out NetworkMousePlayer p)) continue;
                ulong id = client.ClientId;
                if (!p.IsAlive || p.IsPetrified || now < p.PetrifyImmuneUntil) { exposure.Remove(id); continue; }
                Vector3 chest = p.transform.position + Vector3.up * .85f;
                Vector3 rel = chest - eyePos;
                float along = Vector3.Dot(rel, dir);
                bool inBand = along > 0f && along <= beamLength && Mathf.Abs(Vector3.Dot(rel, side)) <= beamWidth * .5f;
                if (!inBand || Shielded(p, chest, players) || Covered(eyePos, chest, p))
                {
                    exposure.Remove(id);
                    continue;
                }
                exposure.TryGetValue(id, out float seconds);
                seconds += Time.fixedDeltaTime;
                if (seconds >= exposureToPetrify)
                {
                    exposure.Remove(id);
                    Transform back = returnPoint ? returnPoint : start;
                    p.ServerPetrify(petrifySeconds, back.position, Quaternion.LookRotation(Flat(back.forward), Vector3.up));
                }
                else exposure[id] = seconds;
            }
        }

        // A mouse is safe if it, or a teammate close in front of it (toward the statue), blocks with the shield toward the eye.
        private bool Shielded(NetworkMousePlayer target, Vector3 chest, System.Collections.Generic.IReadOnlyList<NetworkClient> players)
        {
            Vector3 eyePos = eye.position;
            foreach (var client in players)
            {
                if (!client.PlayerObject || !client.PlayerObject.TryGetComponent(out NetworkMousePlayer guard)) continue;
                if (!guard.IsAlive || guard.IsPetrified || !guard.IsBlocking) continue;
                Vector3 guardPos = guard.transform.position + Vector3.up * .85f;
                Vector3 toEye = Flat(eyePos - guardPos);
                if (toEye.sqrMagnitude < .01f || Vector3.Angle(Flat(guard.transform.forward), toEye) > shieldFacingAngle) continue;
                if (guard == target) return true;
                // The target must be behind the guard, inside a short shadow strip.
                Vector3 shadowDir = -toEye.normalized;
                Vector3 rel = Flat(chest - guardPos);
                float behind = Vector3.Dot(rel, shadowDir);
                if (behind < -.2f || behind > shieldShadowLength) continue;
                if (Mathf.Abs(Vector3.Dot(rel, Vector3.Cross(Vector3.up, shadowDir))) <= shieldShadowHalfWidth) return true;
            }
            return false;
        }

        // Scenery between the eye and the mouse blocks the gaze. Mice, bees, rubble and triggers do not.
        private bool Covered(Vector3 eyePos, Vector3 chest, NetworkMousePlayer target)
        {
            Vector3 rel = chest - eyePos;
            float distance = rel.magnitude;
            if (distance < .01f) return false;
            int count = Physics.RaycastNonAlloc(eyePos, rel / distance, rayHits, distance - .3f, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                var c = rayHits[i].collider;
                if (!c || IsStatue(c)) continue;
                if (c.GetComponentInParent<NetworkMousePlayer>() || c.GetComponentInParent<ForestFlowerBee>()) continue;
                var gazeTarget = c.GetComponentInParent<ForestGazeTarget>();
                if (gazeTarget && gazeTarget.Kind == ForestGazeTarget.TargetKind.Rubble) continue;
                return true;
            }
            return false;
        }

        private bool IsStatue(Collider c)
        {
            if (statueColliders == null) return false;
            foreach (var s in statueColliders) if (s == c) return true;
            return false;
        }

        private static Vector3 Flat(Vector3 v)
        {
            v.y = 0f;
            return v.sqrMagnitude > 1e-6f ? v.normalized : Vector3.forward;
        }

        // ---------- Visuals (everyone) ----------

        private void Update()
        {
            if (!IsSpawned) return;
            double now = Now;
            bool on = GazeActive(now, out float warning, out bool closed);
            Phase current = Current;

            if (beamPivot) beamPivot.localRotation = Quaternion.Euler(0f, current == Phase.Gaze ? SweepAngle(now) : 0f, 0f);
            bool showBeam = on || warning > 0f;
            for (int i = 0; i < beamMaterials.Length; i++)
            {
                if (!beams[i]) continue;
                if (beams[i].enabled != showBeam) beams[i].enabled = showBeam;
                if (!showBeam || !beamMaterials[i]) continue;
                Color c = beamBases[i];
                c.a = on ? beamBases[i].a : beamBases[i].a * .3f * warning;
                if (beamMaterials[i].HasProperty(BaseColorId)) beamMaterials[i].SetColor(BaseColorId, c);
            }

            // Eyes: dark while asleep / closed / done, pulsing during the warning, bright while gazing, dim in the ambush.
            float eyes;
            if (current == Phase.Dormant || current == Phase.Done || closed) eyes = 0f;
            else if (current == Phase.Ambush) eyes = .35f + .15f * Mathf.Sin(Time.time * 4f);
            else if (on) eyes = 1f;
            else if (warning > 0f) eyes = .3f + .7f * Mathf.Abs(Mathf.Sin(Time.time * 18f));
            else eyes = .2f;
            if (Mathf.Abs(eyes - shownEyes) > .01f)
            {
                shownEyes = eyes;
                foreach (var m in eyeMaterials) if (m) m.SetColor(EmissionId, eyeColor * (eyeGlow * eyes + .05f));
                if (eyeLight) { eyeLight.enabled = eyes > .02f; eyeLight.intensity = 6f * eyes; }
            }

            // Crystals glow while ready, dim while recharging, and stay dark until the statue starts gazing.
            for (int i = 0; i < crystalMaterials.Length; i++)
            {
                var m = crystalMaterials[i];
                if (!m) continue;
                bool ready = current == Phase.Gaze && i < crystalReadyAt.Count && now >= crystalReadyAt[i];
                float pulse = ready ? .8f + .2f * Mathf.Sin(Time.time * 3f + i) : .08f;
                m.SetColor(EmissionId, crystalColor * crystalGlow * pulse);
            }
        }

        public override void OnDestroy()
        {
            if (beamMaterials != null) foreach (var m in beamMaterials) if (m) Destroy(m);
            if (eyeMaterials != null) foreach (var m in eyeMaterials) if (m) Destroy(m);
            if (crystalMaterials != null) foreach (var m in crystalMaterials) if (m) Destroy(m);
            base.OnDestroy();
        }
    }
}
