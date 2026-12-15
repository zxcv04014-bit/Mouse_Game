using System;
using System.Collections;
using Unity.Netcode;
using UnityEngine;

namespace ForestTemple
{
    public sealed class ForestMuralPuzzle : NetworkBehaviour
    {
        [Serializable]
        public struct Piece
        {
            public NetworkGrabbable tile;
            public Transform socket;
            public GameObject installedArt;
        }

        [SerializeField] private Piece[] pieces;
        [SerializeField] private Transform[] doors;
        [SerializeField, Tooltip("On: each door swings around its own pivot (standard gate doors are pivoted at the hinge). Off: pivots are door centres.")]
        private bool doorsPivotAtHinge;
        [SerializeField] private Collider gateBlocker;
        [SerializeField, Tooltip("Plays on every client when the gate starts opening.")] private AudioClip gateOpenSound;
        [SerializeField, Range(0f, 1f)] private float gateOpenVolume = .8f;
        [Header("Mural pedestals")]
        [SerializeField, Min(.5f)] private float pedestalForwardOffset = 3.6f;
        [SerializeField, Min(1f)] private float pedestalSpacing = 3.8f;
        [SerializeField, Min(.1f)] private float pedestalHeight = .45f;
        [SerializeField, Min(.25f)] private float pedestalRadius = 1.15f;
        [SerializeField, Min(0f)] private float pedestalPlacementTolerance = .45f;
        [Header("Correct piece on a pedestal: green edge glow, then fade")]
        [SerializeField] private Color acceptGlowColor = new Color(.35f, 1f, .45f);
        [SerializeField, Min(.01f)] private float acceptGlowWidth = .07f;
        [SerializeField, Min(0f), Tooltip("Seconds the green edge glows before the piece starts fading.")] private float acceptGlowSeconds = .9f;
        [SerializeField, Min(.05f), Tooltip("Seconds the piece and its glow take to fade away.")] private float acceptFadeSeconds = 1.1f;
        [Header("Wrong pieces (decoys) on a pedestal")]
        [SerializeField, Min(1), Tooltip("Wrong pieces offered before the whole puzzle resets.")] private int mistakesBeforeReset = 3;
        [SerializeField] private Color wrongGlowColor = new Color(1f, .16f, .1f);
        [SerializeField, Min(.1f), Tooltip("Seconds a wrong piece glows red before it returns to its starting spot.")] private float wrongReturnSeconds = 1.1f;
        [SerializeField, Tooltip("Optional. The forest's synthesized buzz is used when empty.")] private AudioClip wrongSound;
        [SerializeField, Range(0f, 1f)] private float wrongVolume = .8f;
        [SerializeField, Min(2f), Tooltip("Players this close to the pedestals see the piece and mistake count.")] private float statusRange = 16f;
        private readonly NetworkVariable<int> placed = new NetworkVariable<int>();
        private readonly NetworkVariable<int> mistakes = new NetworkVariable<int>();
        private Action[] releaseHandlers, decoyReleaseHandlers;
        private Vector3[] decoyStartPositions;
        private Quaternion[] decoyStartRotations;
        private bool[] decoyReturning;
        private readonly System.Collections.Generic.Dictionary<NetworkGrabbable, (Renderer[] renderers, Material[][] shared)> acceptedLooks
            = new System.Collections.Generic.Dictionary<NetworkGrabbable, (Renderer[], Material[][])>();
        private readonly System.Collections.Generic.List<Coroutine> acceptRoutines = new System.Collections.Generic.List<Coroutine>();
        private float resetMessageUntil = -1f;
        private GUIStyle statusStyle, bannerStyle;
        private NetworkMousePlayer localPlayer;
        private float nextPlayerScan;
        private Vector3[] closedDoorPositions;
        private Quaternion[] closedDoorRotations;
        private ForestGateSwing[] doorSwings;
        private NetworkGrabbable[] decoys;
        private float doorOpening;
        private Vector3[] startingPositions;
        private Quaternion[] startingRotations;
        private readonly Vector3[] pedestalTops = new Vector3[2];
        private GameObject pedestalRoot;

        private void Awake()
        {
            closedDoorPositions = Array.ConvertAll(doors, door => door.position);
            closedDoorRotations = Array.ConvertAll(doors, door => door.rotation);
            if (doors.Length == 2)
                doorSwings = new[] { new ForestGateSwing(doors[0], doors[1], gateOpenSound, gateOpenVolume), new ForestGateSwing(doors[1], doors[0]) };
            decoys = Array.FindAll(transform.parent.GetComponentsInChildren<NetworkGrabbable>(),
                tile => tile.TryGetComponent<ForestTemplePuzzleData>(out var data) && data.role == "decoy");
            startingPositions = Array.ConvertAll(pieces, piece => piece.tile.transform.position);
            startingRotations = Array.ConvertAll(pieces, piece => piece.tile.transform.rotation);
            decoyStartPositions = Array.ConvertAll(decoys, tile => tile.transform.position);
            decoyStartRotations = Array.ConvertAll(decoys, tile => tile.transform.rotation);
            decoyReturning = new bool[decoys.Length];
        }

        private void Start()
        {
            Transform centerSocket = pieces[1].socket;
            float lowestSocket = centerSocket.position.y;
            foreach (var piece in pieces) lowestSocket = Mathf.Min(lowestSocket, piece.socket.position.y);

            pedestalRoot = new GameObject("Mural offering pedestals");
            pedestalRoot.transform.SetParent(transform, false);
            for (int i = 0; i < pedestalTops.Length; i++)
            {
                Vector3 point = centerSocket.position + centerSocket.forward * pedestalForwardOffset
                    + centerSocket.right * ((i - .5f) * pedestalSpacing);
                point.y = lowestSocket;
                float floor = float.NegativeInfinity;
                foreach (var hit in Physics.RaycastAll(point + Vector3.up * .5f, Vector3.down, 8f, ~0, QueryTriggerInteraction.Ignore))
                    if (hit.normal.y > .65f && !hit.collider.attachedRigidbody &&
                        hit.collider.gameObject.scene == gameObject.scene)
                        floor = Mathf.Max(floor, hit.point.y);
                point.y = float.IsNegativeInfinity(floor) ? lowestSocket - 1f : floor;
                pedestalTops[i] = point + Vector3.up * pedestalHeight;

                var stand = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                stand.name = $"Offering pedestal {i + 1}";
                stand.transform.SetParent(pedestalRoot.transform, true);
                stand.transform.position = point + Vector3.up * (pedestalHeight * .5f);
                stand.transform.localScale = new Vector3(pedestalRadius * 2f, pedestalHeight * .5f, pedestalRadius * 2f);
                // A primitive cylinder's default collider is a capsule. Use a flat surface for the tiles.
                var capsule = stand.GetComponent<Collider>();
                capsule.enabled = false;
                Destroy(capsule);
                stand.AddComponent<MeshCollider>().sharedMesh = stand.GetComponent<MeshFilter>().sharedMesh;
                var color = new Color(.36f, .25f, .14f);
                var properties = new MaterialPropertyBlock();
                properties.SetColor("_BaseColor", color);
                properties.SetColor("_Color", color);
                stand.GetComponent<Renderer>().SetPropertyBlock(properties);
            }
        }

        public override void OnNetworkSpawn()
        {
            placed.OnValueChanged += UpdatePieces;
            if (IsServer)
            {
                releaseHandlers = new Action[pieces.Length];
                for (int i = 0; i < pieces.Length; i++)
                {
                    int index = i;
                    releaseHandlers[i] = () => TryInstall(index);
                    pieces[i].tile.ReleasedOnServer += releaseHandlers[i];
                }
                decoyReleaseHandlers = new Action[decoys.Length];
                for (int i = 0; i < decoys.Length; i++)
                {
                    int index = i;
                    decoyReleaseHandlers[i] = () => TryOfferDecoy(index);
                    decoys[i].ReleasedOnServer += decoyReleaseHandlers[i];
                }
            }
            UpdatePieces(0, placed.Value);
        }

        public override void OnNetworkDespawn()
        {
            placed.OnValueChanged -= UpdatePieces;
            if (releaseHandlers == null) return;
            for (int i = 0; i < pieces.Length; i++)
                pieces[i].tile.ReleasedOnServer -= releaseHandlers[i];
            releaseHandlers = null;
            if (decoyReleaseHandlers != null)
                for (int i = 0; i < decoys.Length; i++)
                    decoys[i].ReleasedOnServer -= decoyReleaseHandlers[i];
            decoyReleaseHandlers = null;
        }

        private bool OnPedestal(NetworkGrabbable tile)
        {
            if (!pedestalRoot) return false;
            // Only a piece actually set down on the top counts: not one held or dropped from above it, still in the air.
            if (tile.HasControlLease) return false;
            var body = tile.GetComponent<Rigidbody>();
            Vector3 tileCenter = body.position;
            if (!body.isKinematic && body.linearVelocity.sqrMagnitude > .25f) return false;
            float reach = pedestalRadius + pedestalPlacementTolerance;
            foreach (var top in pedestalTops)
            {
                Vector3 delta = tileCenter - top;
                if (delta.y < -.25f || delta.y > .7f) continue;
                delta.y = 0f;
                if (delta.sqrMagnitude <= reach * reach) return true;
            }
            return false;
        }

        private void TryInstall(int index)
        {
            if ((placed.Value & (1 << index)) != 0 || IsComplete()) return;
            if (OnPedestal(pieces[index].tile)) placed.Value |= 1 << index;
        }

        // A decoy (a mirrored or flipped copy of a mural piece) offered on a pedestal: it glows red, goes back to where it
        // started, and counts as a mistake. Too many mistakes put every piece back and the puzzle starts over.
        private void TryOfferDecoy(int index)
        {
            if (IsComplete() || decoyReturning[index] || !OnPedestal(decoys[index])) return;
            decoyReturning[index] = true;
            decoys[index].PhysicsLocked = true; // nobody can grab it while it glows
            int count = mistakes.Value + 1;
            bool reset = count >= mistakesBeforeReset;
            mistakes.Value = reset ? 0 : count;
            WrongPieceRpc(index, reset);
            StartCoroutine(ReturnDecoyLater(index, reset));
        }

        private IEnumerator ReturnDecoyLater(int index, bool resetAll)
        {
            yield return new WaitForSeconds(wrongReturnSeconds);
            decoyReturning[index] = false;
            decoys[index].PhysicsLocked = false;
            if (resetAll) ResetPuzzle();
            else MoveTile(decoys[index], decoyStartPositions[index], decoyStartRotations[index]);
        }

        private void ResetPuzzle()
        {
            placed.Value = 0;
            mistakes.Value = 0;
            for (int i = 0; i < pieces.Length; i++) MoveTile(pieces[i].tile, startingPositions[i], startingRotations[i]);
            for (int i = 0; i < decoys.Length; i++) MoveTile(decoys[i], decoyStartPositions[i], decoyStartRotations[i]);
        }

        private static void MoveTile(NetworkGrabbable tile, Vector3 position, Quaternion rotation)
        {
            var body = tile.GetComponent<Rigidbody>();
            if (!body.isKinematic) { body.linearVelocity = Vector3.zero; body.angularVelocity = Vector3.zero; }
            body.position = position;
            body.rotation = rotation;
            tile.transform.SetPositionAndRotation(position, rotation);
        }

        [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
        private void WrongPieceRpc(int decoyIndex, bool resetAll)
        {
            if (decoyIndex < 0 || decoyIndex >= decoys.Length) return;
            var tile = decoys[decoyIndex];
            GameSfx.PlayAt(wrongSound ? wrongSound : ForestFlowerRelay.WrongBuzz(), tile.transform.position, wrongVolume, 1f, 3f, 30f);
            if (isActiveAndEnabled) StartCoroutine(FlashWrong(tile));
            if (resetAll) resetMessageUntil = Time.unscaledTime + wrongReturnSeconds + 3f;
        }

        private IEnumerator FlashWrong(NetworkGrabbable tile)
        {
            var outline = CreateOutline(tile.transform, tile.GetComponentsInChildren<Renderer>());
            for (float t = 0f; t < wrongReturnSeconds && outline; t += Time.deltaTime)
            {
                float fade = 1f - Mathf.Clamp01((t - (wrongReturnSeconds - .25f)) / .25f);
                SetOutline(outline, (Mathf.Sin(t * 22f) > 0f ? 1f : .35f) * fade, wrongGlowColor);
                yield return null;
            }
            if (outline) { Destroy(outline.sharedMaterial); Destroy(outline.gameObject); }
        }

        private void UpdatePieces(int previous, int current)
        {
            for (int i = 0; i < pieces.Length; i++)
            {
                bool installed = (current & (1 << i)) != 0;
                bool justPlaced = installed && previous != current && (previous & (1 << i)) == 0;
                pieces[i].installedArt.SetActive(installed);
                if (justPlaced && isActiveAndEnabled)
                {
                    // Freeze it on the pedestal (no grabbing, no falling) but keep it visible for the glow and fade.
                    SetTileVisible(pieces[i].tile, false, true);
                    acceptRoutines.Add(StartCoroutine(AcceptPiece(pieces[i].tile)));
                }
                else
                {
                    if (!installed) RestoreLook(pieces[i].tile);
                    SetTileVisible(pieces[i].tile, !installed);
                }
            }
            if (current == 0 && previous != 0)
            {
                // Puzzle reset: stop any glow still running and give every piece its own look back.
                foreach (var routine in acceptRoutines) if (routine != null) StopCoroutine(routine);
                acceptRoutines.Clear();
                for (int i = 0; i < pieces.Length; i++)
                {
                    foreach (var line in pieces[i].tile.GetComponentsInChildren<LineRenderer>()) Destroy(line.gameObject);
                    RestoreLook(pieces[i].tile);
                    SetTileVisible(pieces[i].tile, true);
                }
            }
            foreach (var decoy in decoys)
                SetTileVisible(decoy, !IsComplete());
        }

        private static void SetTileVisible(NetworkGrabbable tile, bool visible, bool keepRenderers = false)
        {
            if (!keepRenderers)
                foreach (var renderer in tile.GetComponentsInChildren<Renderer>())
                    if (!(renderer is LineRenderer)) renderer.enabled = visible;
            tile.GetComponent<Collider>().enabled = visible;
            tile.GetComponent<GrabbableObject>().enabled = visible;
            tile.enabled = visible;
            if (!visible) tile.GetComponent<Rigidbody>().isKinematic = true;
        }

        // A correct piece: a green line glows around its edge, then piece and glow fade out together.
        private IEnumerator AcceptPiece(NetworkGrabbable tile)
        {
            var renderers = tile.GetComponentsInChildren<Renderer>();
            if (!acceptedLooks.ContainsKey(tile))
                acceptedLooks[tile] = (renderers, Array.ConvertAll(renderers, r => r.sharedMaterials));
            var outline = CreateOutline(tile.transform, renderers);
            var materials = new System.Collections.Generic.List<Material>();
            foreach (var renderer in renderers)
                if (renderer.enabled) materials.AddRange(renderer.materials); // per-tile copies, safe to fade

            for (float t = 0f; t < acceptGlowSeconds; t += Time.deltaTime)
            {
                // Quick flash in, then a gentle pulse while it glows.
                float glow = Mathf.Clamp01(t / .2f) * (.8f + .2f * Mathf.Sin(t * 14f));
                SetOutline(outline, glow);
                yield return null;
            }
            foreach (var material in materials) MakeFadeable(material);
            for (float t = 0f; t < acceptFadeSeconds; t += Time.deltaTime)
            {
                float left = 1f - Mathf.SmoothStep(0f, 1f, t / acceptFadeSeconds);
                SetOutline(outline, left);
                foreach (var material in materials) SetAlpha(material, left);
                yield return null;
            }
            if (outline) { Destroy(outline.sharedMaterial); Destroy(outline.gameObject); }
            foreach (var renderer in renderers) if (renderer) renderer.enabled = false;
        }

        // Undo the per-tile faded material copies made by AcceptPiece.
        private void RestoreLook(NetworkGrabbable tile)
        {
            if (!acceptedLooks.TryGetValue(tile, out var look)) return;
            acceptedLooks.Remove(tile);
            for (int i = 0; i < look.renderers.Length; i++)
            {
                if (!look.renderers[i]) continue;
                foreach (var copy in look.renderers[i].materials) Destroy(copy);
                look.renderers[i].sharedMaterials = look.shared[i];
            }
        }

        private LineRenderer CreateOutline(Transform tile, Renderer[] renderers)
        {
            // Box around every mesh of the tile, in the tile's own space; the thinnest axis is its face normal.
            bool any = false;
            var bounds = new Bounds();
            foreach (var renderer in renderers)
            {
                if (!renderer.TryGetComponent(out MeshFilter filter) || !filter.sharedMesh) continue;
                Bounds mesh = filter.sharedMesh.bounds;
                for (int c = 0; c < 8; c++)
                {
                    Vector3 corner = mesh.center + Vector3.Scale(mesh.extents, new Vector3((c & 1) == 0 ? -1 : 1, (c & 2) == 0 ? -1 : 1, (c & 4) == 0 ? -1 : 1));
                    Vector3 local = tile.InverseTransformPoint(renderer.transform.TransformPoint(corner));
                    if (!any) { bounds = new Bounds(local, Vector3.zero); any = true; }
                    else bounds.Encapsulate(local);
                }
            }
            if (!any) return null;
            Vector3 size = bounds.size;
            int normal = size.x <= size.y && size.x <= size.z ? 0 : size.y <= size.z ? 1 : 2;
            int a = (normal + 1) % 3, b = (normal + 2) % 3;
            Vector3 half = bounds.extents * 1.04f;
            var go = new GameObject("Accepted piece glow");
            go.transform.SetParent(tile, false);
            var line = go.AddComponent<LineRenderer>();
            line.useWorldSpace = false;
            line.loop = true;
            line.positionCount = 4;
            line.numCornerVertices = 3;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            line.sharedMaterial = CerberusBoss.CerberusFireRing.CreateAdditiveMaterial();
            // The line is in tile space, so undo the tile's scale for a constant world width.
            float scale = Mathf.Max(.0001f, (tile.lossyScale.x + tile.lossyScale.y + tile.lossyScale.z) / 3f);
            line.widthMultiplier = acceptGlowWidth / scale;
            float[] sa = { -1f, 1f, 1f, -1f }, sb = { -1f, -1f, 1f, 1f };
            for (int i = 0; i < 4; i++)
            {
                Vector3 point = bounds.center;
                point[a] += half[a] * sa[i];
                point[b] += half[b] * sb[i];
                line.SetPosition(i, point);
            }
            SetOutline(line, 0f);
            return line;
        }

        private void SetOutline(LineRenderer line, float strength) => SetOutline(line, strength, acceptGlowColor);

        private static void SetOutline(LineRenderer line, float strength, Color tint)
        {
            if (!line) return;
            // Additive: brightness comes from alpha, so >1 strength reads as a bright glow on the colour.
            Color color = tint * (1f + strength);
            color.a = Mathf.Clamp01(strength);
            line.startColor = line.endColor = color;
        }

        private static void MakeFadeable(Material m)
        {
            if (!m) return;
            m.SetFloat("_Surface", 1f);
            m.SetFloat("_Blend", 0f);
            m.SetOverrideTag("RenderType", "Transparent");
            m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_SrcBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
            m.SetFloat("_DstBlendAlpha", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_ZWrite", 0f);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        }

        private static void SetAlpha(Material m, float alpha)
        {
            if (!m) return;
            foreach (var property in new[] { "_BaseColor", "_Color" })
            {
                if (!m.HasProperty(property)) continue;
                Color color = m.GetColor(property);
                color.a = alpha;
                m.SetColor(property, color);
            }
        }

        private float nextRestCheck;

        private void FixedUpdate()
        {
            if (!IsSpawned) return;
            // A piece dropped from above lands a moment after it is let go: check pieces at rest a few times a second.
            if (IsServer && Time.time >= nextRestCheck && !IsComplete())
            {
                nextRestCheck = Time.time + .2f;
                for (int i = 0; i < pieces.Length; i++) if (pieces[i].tile) TryInstall(i);
                for (int i = 0; i < decoys.Length; i++) if (decoys[i]) TryOfferDecoy(i);
            }
            float wasOpening = doorOpening;
            doorOpening = Mathf.MoveTowards(doorOpening, IsComplete() ? 1f : 0f, Time.fixedDeltaTime / 1.2f);
            // Hinge-pivoted doors play the creak from their ForestGateSwing; centre-pivoted ones here.
            if (gateOpenSound && !doorsPivotAtHinge && doors.Length == 2 && wasOpening <= 0f && doorOpening > 0f)
                GameSfx.PlayAt(gateOpenSound, (doors[0].position + doors[1].position) * .5f, gateOpenVolume, UnityEngine.Random.Range(.95f, 1.05f), 3f, 35f);
            if (doors.Length == 2 && doorsPivotAtHinge)
            {
                float swing = 95f * Mathf.SmoothStep(0f, 1f, doorOpening);
                doorSwings[0].Apply(swing);
                doorSwings[1].Apply(swing);
            }
            else if (doors.Length == 2)
            {
                Vector3 separation = closedDoorPositions[0] - closedDoorPositions[1];
                for (int i = 0; i < doors.Length; i++)
                {
                    float side = i == 0 ? 1f : -1f;
                    Vector3 hinge = closedDoorPositions[i] + separation * (.5f * side);
                    Quaternion swing = Quaternion.AngleAxis(-side * 95f * Mathf.SmoothStep(0f, 1f, doorOpening), Vector3.up);
                    doors[i].SetPositionAndRotation(
                        hinge + swing * (closedDoorPositions[i] - hinge),
                        swing * closedDoorRotations[i]);
                }
            }
            gateBlocker.enabled = doorOpening < 1f;

            if (!IsServer) return;
            for (int i = 0; i < pieces.Length; i++)
            {
                if ((placed.Value & (1 << i)) != 0) continue;
                var body = pieces[i].tile.GetComponent<Rigidbody>();
                if (body.isKinematic || body.position.y >= startingPositions[i].y - 6f) continue;
                body.position = startingPositions[i];
                body.rotation = startingRotations[i];
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }
        }

        private bool IsComplete() => placed.Value == (1 << pieces.Length) - 1;

        /// <summary>Test cheat (server): every mural piece counts as installed.</summary>
        public bool ServerDevSolve()
        {
            if (!IsServer || !IsSpawned || pieces == null || pieces.Length == 0 || IsComplete()) return false;
            placed.Value = (1 << pieces.Length) - 1;
            return true;
        }

        // Near the pedestals: pieces placed and mistakes left. After a reset: a short banner saying it started over.
        private void OnGUI()
        {
            if (Event.current.type != EventType.Repaint || !IsSpawned || !pedestalRoot) return;
            if (MouseSceneTransition.IsTransitioning || MouseRoomMenuView.CapturesGameplayInput) return;
            if (!localPlayer && Time.unscaledTime >= nextPlayerScan)
            {
                nextPlayerScan = Time.unscaledTime + 1f;
                foreach (var p in FindObjectsByType<NetworkMousePlayer>(FindObjectsSortMode.None))
                    if (p.IsSpawned && p.IsOwner) { localPlayer = p; break; }
            }
            if (!localPlayer) return;
            statusStyle ??= new GUIStyle { font = MouseUiFont.Shared, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter,
                fontSize = 20, normal = { textColor = new Color(1f, .93f, .78f) } };
            bannerStyle ??= new GUIStyle(statusStyle) { fontSize = 30, normal = { textColor = new Color(1f, .45f, .38f) } };

            if (resetMessageUntil > Time.unscaledTime)
            {
                GUI.Label(new Rect(0f, Screen.height * .30f, Screen.width, 50f), "세 번 틀려서 벽화 조각이 모두 처음 자리로 돌아갔어요", bannerStyle);
            }
            Vector3 center = (pedestalTops[0] + pedestalTops[1]) * .5f;
            if (IsComplete() || (localPlayer.transform.position - center).sqrMagnitude > statusRange * statusRange) return;
            int count = 0;
            for (int i = 0; i < pieces.Length; i++) if ((placed.Value & (1 << i)) != 0) count++;
            string hearts = "";
            for (int i = 0; i < mistakesBeforeReset; i++) hearts += i < mistakesBeforeReset - mistakes.Value ? "●" : "○";
            string text = $"벽화 조각  {count} / {pieces.Length}      남은 기회  {hearts}";
            var box = new Rect(0f, Screen.height * .16f, Screen.width, 32f);
            GUI.color = new Color(0f, 0f, 0f, .6f);
            GUI.Label(new Rect(box.x + 2f, box.y + 2f, box.width, box.height), text, statusStyle);
            GUI.color = Color.white;
            GUI.Label(box, text, statusStyle);
        }
    }

    internal sealed class ForestZoneHint
    {
        private GUIStyle style;
        private double shownAt = -1d;

        public void Draw(bool visible, string message, float top = .10f)
        {
            if (Event.current.type != EventType.Repaint) return;
            if (!visible || MouseSceneTransition.IsTransitioning || MouseRoomMenuView.CapturesGameplayInput)
            {
                shownAt = -1d;
                return;
            }
            double now = Time.unscaledTimeAsDouble;
            if (shownAt < 0d) shownAt = now;
            float move = Mathf.SmoothStep(0f, 1f, (float)(now - shownAt - 1.4d) / .65f);
            style ??= new GUIStyle
            {
                font = MouseUiFont.Shared,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                wordWrap = true,
                normal = { textColor = new Color(1f, .90f, .68f) }
            };
            float introSize = Mathf.Clamp(Screen.height * .041f, 24f, 44f);
            float objectiveSize = Mathf.Clamp(Screen.height * .022f, 15f, 24f);
            style.fontSize = Mathf.RoundToInt(Mathf.Lerp(introSize, objectiveSize, move));
            float width = Screen.width * .88f;
            float height = style.fontSize * 3f;
            float centerY = Screen.height * Mathf.Lerp(.5f, top, move);
            var bounds = new Rect((Screen.width - width) * .5f, centerY - height * .5f, width, height);
            GUI.Label(bounds, message, style);
        }
    }
}
