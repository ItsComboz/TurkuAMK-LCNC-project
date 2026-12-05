using UnityEngine;

/// <summary>Small runtime-only line renderer used to make Mihail attacks readable.</summary>
public sealed class SlabMihailTelegraph : MonoBehaviour
{
    private LineRenderer line;
    private Material ownedMaterial;
    private Sprite ownedSprite;
    private SpriteRenderer marker;

    public static SlabMihailTelegraph Target(Sprite artwork, Vector2 center,float radius,float duration,int sortingOrder)
    {
        if(!artwork)return Circle(center,radius,new Color(1,.2f,.1f,.8f),duration);
        var go=new GameObject("Mihail ground target");
        var result=go.AddComponent<SlabMihailTelegraph>();
        result.ownedSprite=Sprite.Create(artwork.texture,artwork.rect,new Vector2(.5f,.5f),artwork.pixelsPerUnit,0,SpriteMeshType.FullRect);
        result.marker=go.AddComponent<SpriteRenderer>();result.marker.sprite=result.ownedSprite;
        result.marker.sortingOrder=sortingOrder;result.marker.color=new Color(1,1,1,.8f);
        go.transform.position=center;go.transform.localScale=new Vector3(radius*2/result.ownedSprite.bounds.size.x,radius*2/result.ownedSprite.bounds.size.y,1);
        HorsingAround.Networking.NetworkManager.Instance?.RegisterTransient(go, true);
        Destroy(go,Mathf.Max(.01f,duration));return result;
    }

    public void SetCenter(Vector2 point) { transform.position=point; }

    public static SlabMihailTelegraph Circle(Vector2 center, float radius, Color color, float duration)
    {
        var telegraph = Create(color, duration, 40);
        telegraph.DrawCircle(center, radius);
        return telegraph;
    }

    public static SlabMihailTelegraph Line(Vector2 start, Vector2 end, Color color, float duration)
    {
        var telegraph = Create(color, duration, 2);
        telegraph.line.positionCount = 2;
        telegraph.line.SetPosition(0, start);
        telegraph.line.SetPosition(1, end);
        return telegraph;
    }

    private static SlabMihailTelegraph Create(Color color, float duration, int pointCount)
    {
        var gameObject = new GameObject("Mihail Attack Telegraph");
        var telegraph = gameObject.AddComponent<SlabMihailTelegraph>();
        telegraph.line = gameObject.AddComponent<LineRenderer>();
        telegraph.line.useWorldSpace = true;
        telegraph.line.loop = pointCount > 2;
        telegraph.line.positionCount = pointCount;
        telegraph.line.startWidth = .08f;
        telegraph.line.endWidth = .08f;
        telegraph.line.startColor = color;
        telegraph.line.endColor = color;
        telegraph.ownedMaterial = new Material(Shader.Find("Sprites/Default"));
        telegraph.line.sharedMaterial = telegraph.ownedMaterial;
        telegraph.line.sortingOrder = 3;
        Destroy(gameObject, Mathf.Max(.01f, duration));
        return telegraph;
    }

    private void DrawCircle(Vector2 center, float radius)
    {
        for (int i = 0; i < line.positionCount; i++)
        {
            float angle = i * Mathf.PI * 2f / line.positionCount;
            line.SetPosition(i, center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius);
        }
    }

    private void OnDestroy() { if (ownedMaterial) Destroy(ownedMaterial); if(ownedSprite)Destroy(ownedSprite); }
}
