using System;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>One short, ground-sorted concrete burst shared by every jump direction.</summary>
public sealed class SlabMihailImpactEffect : MonoBehaviour
{
    [Serializable]
    public sealed class Settings
    {
        public bool enabled = true;
        [Tooltip("Particle sprite material included in the boss prefab so it is retained in player builds.")]
        public Material material;
        [Range(0, 24)] public int fragmentCount = 11;
        [Range(0, 12)] public int dustCount = 6;
        [Min(.05f)] public float lifetime = .85f;
        public Vector2 fragmentSize = new Vector2(.065f, .13f);
        public Vector2 fragmentSpeed = new Vector2(1.8f, 3.4f);
        public Vector2 fragmentLift = new Vector2(2.4f, 3.5f);
        [Min(.1f)] public float gravity = 9;
        [Min(.1f)] public float groundDrag = 3.5f;
        [Range(.1f, 1)] public float groundDepth = .35f;
        [Range(0, 1)] public float fragmentOpacity = .86f;
        public Color concreteDark = new Color(.32f, .26f, .21f, 1);
        public Color concreteLight = new Color(.53f, .43f, .34f, 1);
        public Vector2 dustSize = new Vector2(.24f, .43f);
        [Range(0, .5f)] public float dustOpacity = .19f;
        public Color dustColor = new Color(.56f, .41f, .29f, 1);
        [Min(.001f)] public float dustFadeIn = .04f;
        [Tooltip("Sort by the impact's fixed ground point, like actors and props. Foreground fragments can cross the feet without appearing on roofs.")]
        public bool sortByGroundDepth = true;
        [Tooltip("Fallback ground order when depth sorting is disabled.")]
        public int sortingOrder = 4;
    }

    private struct Particle
    {
        public Vector2 velocity, offset;
        public float lift, size, angle, spin, duration;
        public Color color;
        public bool dust;
        public SpriteRenderer renderer;
    }

    private Settings settings;
    private Particle[] particles;
    private Texture2D fragmentTexture, dustTexture;
    private Sprite fragmentSprite, dustSprite;
    private Material material;
    private float elapsed;
    public static SlabMihailImpactEffect Play(Vector3 point, Settings settings, int sortingLayer, int seed = 0)
    {
        if (settings == null || !settings.enabled || settings.fragmentCount + settings.dustCount <= 0) return null;
        var go = new GameObject("Mihail landing concrete and dust");
        go.transform.position = new Vector3(point.x, point.y, 0);
        var effect = go.AddComponent<SlabMihailImpactEffect>();
        effect.Initialize(settings, sortingLayer, seed);
        return effect;
    }

    private void Initialize(Settings value, int sortingLayer, int seed)
    {
        settings = value;
        var random = new System.Random(seed == 0 ? GetEntityId().GetHashCode() : seed);
        float Range(float a, float b) => Mathf.Lerp(a, b, (float)random.NextDouble());
        int fragments = Mathf.Clamp(settings.fragmentCount, 0, 24), dust = Mathf.Clamp(settings.dustCount, 0, 12);
        material = settings.material ? new Material(settings.material) : new Material(Shader.Find("HorsingAround/MihailImpact"));
        material.name = "Mihail landing dust";material.hideFlags = HideFlags.HideAndDontSave;
        fragmentSprite = CreateSprite(false, out fragmentTexture);
        dustSprite = CreateSprite(true, out dustTexture);
        particles = new Particle[fragments + dust];
        for (int i = 0; i < particles.Length; i++)
        {
            bool isDust = i >= fragments;
            float angle = (i + Range(.1f,.9f)) * Mathf.PI * 2 / Mathf.Max(1, isDust ? dust : fragments);
            Vector2 direction = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            var image = new GameObject(isDust ? "Low landing dust" : "Concrete fragment").AddComponent<SpriteRenderer>();
            image.transform.SetParent(transform, false);
            image.sprite = isDust ? dustSprite : fragmentSprite;
            image.sharedMaterial = material;
            image.sortingLayerID = sortingLayer;
            image.sortingOrder = isDust ? 0 : 1;
            particles[i] = new Particle
            {
                renderer = image, dust = isDust, offset = direction * Range(.015f,.13f),
                velocity = direction * (isDust ? Range(.7f,1.3f) : Range(settings.fragmentSpeed.x,settings.fragmentSpeed.y)),
                lift = isDust ? Range(.1f,.24f) : Range(settings.fragmentLift.x,settings.fragmentLift.y),
                size = isDust ? Range(settings.dustSize.x,settings.dustSize.y) : Range(settings.fragmentSize.x,settings.fragmentSize.y),
                angle = Range(-Mathf.PI,Mathf.PI), spin = Range(-7,7),
                duration = Mathf.Max(.05f,settings.lifetime * (isDust ? Range(.7f,1) : Range(.65f,.95f))),
                color = isDust ? settings.dustColor : Color.Lerp(settings.concreteDark,settings.concreteLight,Range(0,1))
            };
        }
        // Particles share the same sprite sorting path as actors and props.
        if (settings.sortByGroundDepth)
        {
            var group = gameObject.AddComponent<SortingGroup>();group.sortingLayerID = sortingLayer;
            gameObject.AddComponent<ActorDepthSorting>().SetGroundOffset(Vector2.zero);
        }
        else foreach (var p in particles) p.renderer.sortingOrder += settings.sortingOrder;
        Draw();
    }

    private static Sprite CreateSprite(bool dust, out Texture2D texture)
    {
        const int size = 8;
        texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = dust ? "Pixel landing dust" : "Pixel concrete chip",
            filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave
        };
        var pixels = new Color[size*size];
        for (int y=0;y<size;y++) for (int x=0;x<size;x++)
        {
            float distance = new Vector2((x-3.5f)/4, (y-3.5f)/4).magnitude;
            if (dust) pixels[y*size+x] = new Color(1,1,1,Mathf.SmoothStep(0,1,(1-distance)/.55f));
            else if (x>=1 && x<=6 && y>=1 && y<=6 && !(x==1&&y==6) && !(x==6&&y==1))
                pixels[y*size+x] = x==1 || x==6 || y==1 || y==6 ? new Color(.3f,.28f,.27f,1) : Color.white;
        }
        texture.SetPixels(pixels);texture.Apply(false,true);
        var sprite = Sprite.Create(texture,new Rect(0,0,size,size),Vector2.one*.5f,size,0,SpriteMeshType.FullRect);
        sprite.name=texture.name;sprite.hideFlags=HideFlags.HideAndDontSave;return sprite;
    }

    private void Update()
    {
        if (settings == null) return;
        // A lethal landing may immediately pause gameplay for Game Over.
        // Finish the already launched debris instead of leaving a frozen cloud.
        elapsed += Time.unscaledDeltaTime;
        if (elapsed >= Mathf.Max(.05f,settings.lifetime)) { Destroy(gameObject); return; }
        Draw();
    }

    private void Draw()
    {
        foreach (var p in particles)
        {
            bool visible = elapsed < p.duration;
            p.renderer.enabled = visible;
            if (!visible) continue;
            float t=elapsed/p.duration;
            float drag=Mathf.Max(.1f,settings.groundDrag);
            Vector2 point=p.offset+p.velocity*((1-Mathf.Exp(-drag*elapsed))/drag);
            point.y*=settings.groundDepth;
            Color color=p.color;
            float size=p.size, angle=0;
            if (p.dust)
            {
                point.y+=p.lift*elapsed;
                color.a=settings.dustOpacity*Mathf.Clamp01(elapsed/Mathf.Max(.001f,settings.dustFadeIn))*Mathf.Pow(1-t,1.5f);
                size*=.65f+t*.85f;
            }
            else
            {
                point.y+=Mathf.Max(0,p.lift*elapsed-.5f*settings.gravity*elapsed*elapsed);
                color.a=settings.fragmentOpacity*Mathf.Clamp01((1-t)/.35f);
                angle=(p.angle+p.spin*elapsed)*Mathf.Rad2Deg;
            }
            p.renderer.color=color;
            p.renderer.transform.localPosition=point;
            p.renderer.transform.localScale=new Vector3(size,size*(p.dust ? .42f : .76f),1);
            p.renderer.transform.localRotation=Quaternion.Euler(0,0,angle);
        }
    }

    private void OnDestroy()
    {
        if (material) Destroy(material);
        if (fragmentSprite) Destroy(fragmentSprite);
        if (dustSprite) Destroy(dustSprite);
        if (fragmentTexture) Destroy(fragmentTexture);
        if (dustTexture) Destroy(dustTexture);
    }
}
