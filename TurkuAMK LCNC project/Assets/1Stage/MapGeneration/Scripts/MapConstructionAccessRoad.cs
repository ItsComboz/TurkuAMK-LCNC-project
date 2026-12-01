using System.Collections.Generic;
using UnityEngine;

/// <summary>Ground artwork beyond the arena fence, never a traversable extension.</summary>
[DisallowMultipleComponent]
public sealed class MapConstructionAccessRoad : MonoBehaviour
{
    [SerializeField, Min(.1f)] private float width = 6.5f;
    [SerializeField, Min(1)] private float length = 60;
    [SerializeField, Min(.01f)] private float blendWidth = .8f;
    private readonly List<Sprite> sprites = new List<Sprite>();

    public void Configure(SpriteRenderer ground,Material fringe,Vector2 start,float roadLength,float roadWidth,float fade)
    {
        length=roadLength;width=roadWidth;blendWidth=fade;
        var source=ground.sprite;
        Vector2 scale=ground.transform.lossyScale;
        scale=new Vector2(Mathf.Abs(scale.x),Mathf.Abs(scale.y));
        float unitX=scale.x/source.pixelsPerUnit,unitY=scale.y/source.pixelsPerUnit;
        int rowsRemaining=Mathf.Max(1,Mathf.RoundToInt(width/unitY));
        float bottom=start.y-rowsRemaining*unitY*.5f;
        while(rowsRemaining>0)
        {
            int height=Mathf.Min(rowsRemaining,(int)source.rect.height);
            int remaining=Mathf.Max(1,Mathf.RoundToInt(length/unitX));float cursor=start.x;
            while(remaining>0)
            {
                int columns=Mathf.Min((int)source.rect.width,remaining);
                var rect=new Rect(source.rect.x,source.rect.y,columns,height);
                var sprite=Sprite.Create(source.texture,rect,new Vector2(.5f,.5f),source.pixelsPerUnit,0,SpriteMeshType.FullRect);
                sprite.name="Access road sand";sprites.Add(sprite);
                var tile=new GameObject("Access road ground");tile.transform.SetParent(transform,false);
                tile.transform.position=new Vector3(cursor+columns*unitX*.5f,bottom+height*unitY*.5f,ground.transform.position.z);
                tile.transform.localScale=new Vector3(scale.x,scale.y,1);
                var image=tile.AddComponent<SpriteRenderer>();image.sprite=sprite;image.sharedMaterials=ground.sharedMaterials;
                image.color=ground.color;image.sortingLayerID=ground.sortingLayerID;image.sortingOrder=ground.sortingOrder;
                cursor+=columns*unitX;remaining-=columns;
            }
            bottom+=height*unitY;rowsRemaining-=height;
        }
        if(fringe) gameObject.AddComponent<MapGroundEdgeBlend>().Configure(transform,fringe,blendWidth,.12f,.45f,1,true,true);
    }

    private void OnDestroy()
    {
        foreach(var sprite in sprites)if(sprite)Destroy(sprite);
    }
}
