using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;

// Passive practice target with replicated HP and a small hit reaction.
[DisallowMultipleComponent, RequireComponent(typeof(MouseHealth))]
public sealed class MouseTrainingDummy : NetworkBehaviour
{
    [SerializeField] private Transform visualRoot;
    private MouseHealth health;
    private Collider body;
    private Quaternion restRotation;
    private Canvas bar;
    private Image fill;
    private Text label;
    private void Awake()
    {
        health = GetComponent<MouseHealth>(); body = GetComponent<Collider>();
        if (visualRoot) restRotation = visualRoot.localRotation;
    }
    public override void OnNetworkSpawn() => BuildBar();
    private void LateUpdate()
    {
        if (!IsSpawned) return;
        if (visualRoot)
        {
            float hit = Mathf.Clamp01(1 - (Time.time - health.LastHitTime) / .35f);
            float tilt = health.IsDead ? 65 : 0;
            visualRoot.localRotation = restRotation * Quaternion.Euler(tilt, 0, Mathf.Sin((Time.time-health.LastHitTime)*40) * hit * 5);
        }
        if (bar)
        {
            bar.transform.position = new Vector3(transform.position.x, body.bounds.max.y + .05f, transform.position.z);
            if (Camera.main) bar.transform.rotation = Camera.main.transform.rotation;
            fill.rectTransform.sizeDelta = new Vector2(216f * health.CurrentHearts / health.MaximumHearts, 10);
            fill.color = new Color(.85f,.18f,.12f);
            label.text = health.IsDead ? "RESETTING..." : "DUMMY  " + health.CurrentHearts + " / " + health.MaximumHearts;
        }
    }
    private void BuildBar()
    {
        var root = new GameObject("Dummy health", typeof(RectTransform), typeof(Canvas)); root.transform.SetParent(transform,false);
        bar = root.GetComponent<Canvas>(); bar.renderMode = RenderMode.WorldSpace; bar.GetComponent<RectTransform>().sizeDelta = new Vector2(220,52); root.transform.localScale = Vector3.one * .007f;
        Panel("Bar background",root.transform,new Vector2(0,-12),new Vector2(220,14),new Color(.08f,.06f,.05f,.9f));
        fill = Panel("HP",root.transform,new Vector2(0,-12),new Vector2(216,10),Color.red); fill.rectTransform.pivot = new Vector2(0,.5f); fill.rectTransform.anchoredPosition = new Vector2(-108,-12);
        var title = new GameObject("HP count",typeof(RectTransform),typeof(Text)); title.transform.SetParent(root.transform,false); title.GetComponent<RectTransform>().sizeDelta = new Vector2(280,30); title.GetComponent<RectTransform>().anchoredPosition = new Vector2(0,12);
        label=title.GetComponent<Text>();label.font=Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");label.fontSize=23;label.alignment=TextAnchor.MiddleCenter;label.color=Color.white;label.raycastTarget=false;
    }
    private static Image Panel(string name,Transform parent,Vector2 position,Vector2 size,Color color)
    {
        var go=new GameObject(name,typeof(RectTransform),typeof(Image));go.transform.SetParent(parent,false);var rect=go.GetComponent<RectTransform>();rect.anchoredPosition=position;rect.sizeDelta=size;var image=go.GetComponent<Image>();image.color=color;image.raycastTarget=false;return image;
    }
}
