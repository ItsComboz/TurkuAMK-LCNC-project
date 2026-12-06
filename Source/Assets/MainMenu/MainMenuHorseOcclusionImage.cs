using UnityEngine;
using UnityEngine.Sprites;
using UnityEngine.UI;

/// <summary>Redraws only the original horse silhouette above its lobby companion.</summary>
public sealed class MainMenuHorseOcclusionImage : Image
{
    private Material silhouetteMaterial;
    private Material patchMaterial;
    private Texture2D silhouetteMask;
    private const int MaskX = 1146, MaskY = 632, MaskWidth = 219, MaskHeight = 209;

    public void Configure(Sprite source, Material basis)
    {
        sprite = source;
        var pixels = new byte[MaskWidth * MaskHeight];
        for (int i = 0; i < Spans.Length; i += 4)
            for (int y = Spans[i]; y < Spans[i+1]; y++)
                for (int x = Spans[i+2]; x < Spans[i+3]; x++)
                    if (x >= MaskX && x < MaskX+MaskWidth && y >= MaskY && y < MaskY+MaskHeight)
                        pixels[(MaskHeight-1-(y-MaskY))*MaskWidth + x-MaskX] = 255;
        silhouetteMask = new Texture2D(MaskWidth, MaskHeight, TextureFormat.R8, false, true) {
            name = "Lobby horse silhouette", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave };
        silhouetteMask.SetPixelData(pixels, 0); silhouetteMask.Apply(false, true);
        silhouetteMaterial = new Material(basis) { hideFlags = HideFlags.HideAndDontSave };
        silhouetteMaterial.EnableKeyword("MENU_SILHOUETTE_CLIP");
        silhouetteMaterial.SetTexture("_SilhouetteMask", silhouetteMask);
        Vector4 uv = DataUtility.GetOuterUV(source);
        silhouetteMaterial.SetVector("_SilhouetteRect", new Vector4(
            Mathf.Lerp(uv.x,uv.z,MaskX/1672f), Mathf.Lerp(uv.y,uv.w,1-(MaskY+MaskHeight)/941f),
            Mathf.Lerp(uv.x,uv.z,(MaskX+MaskWidth)/1672f), Mathf.Lerp(uv.y,uv.w,1-MaskY/941f)));
        material = silhouetteMaterial;
    }
    public Material CreatePatchMaterial(Sprite patch, Material basis)
    {
        patchMaterial = new Material(basis) { hideFlags = HideFlags.HideAndDontSave };
        patchMaterial.EnableKeyword("MENU_SILHOUETTE_CLIP");
        patchMaterial.SetTexture("_SilhouetteMask", silhouetteMask);
        patchMaterial.SetVector("_SilhouetteRect", DataUtility.GetOuterUV(patch));
        return patchMaterial;
    }
    public void SetPixelSize(float size)
    {
        if (silhouetteMaterial) silhouetteMaterial.SetFloat("_PixelSize", size);
        if (patchMaterial) patchMaterial.SetFloat("_PixelSize", size);
    }
    protected override void OnDestroy()
    {
        base.OnDestroy();
        if (Application.isPlaying) { if (silhouetteMaterial) Destroy(silhouetteMaterial); if (patchMaterial) Destroy(patchMaterial); if (silhouetteMask) Destroy(silhouetteMask); }
        else { if (silhouetteMaterial) DestroyImmediate(silhouetteMaterial); if (patchMaterial) DestroyImmediate(patchMaterial); if (silhouetteMask) DestroyImmediate(silhouetteMask); }
    }
    // Pixel-row geometry traced to the dark outline of the 1672 x 941 source.
    // Separate spans retain the empty space between the boots. The previous
    // coarse polygon included wedges of sand over the companion's leg.
    // Each group is yMin, yMax, xMin, xMax (top-left source coordinates).
    private static readonly ushort[] Spans = {
        635,636,1219,1230,
        636,637,1219,1229,
        637,640,1219,1250,
        640,641,1219,1252,
        641,642,1204,1252,
        642,643,1202,1243,
        643,644,1202,1244,
        644,645,1201,1244,
        645,647,1201,1245,
        647,648,1200,1245,
        648,650,1200,1246,
        650,651,1205,1246,
        651,652,1210,1248,
        652,653,1202,1250,
        653,654,1205,1261,
        654,655,1204,1262,
        655,657,1200,1262,
        657,658,1199,1262,
        658,659,1193,1262,
        659,660,1192,1262,
        660,661,1192,1264,
        661,662,1193,1267,
        662,663,1185,1267,
        663,664,1192,1258,
        664,665,1185,1258,
        665,667,1192,1259,
        667,670,1192,1268,
        670,671,1192,1245,
        671,672,1192,1265,
        672,673,1186,1263,
        673,674,1186,1262,
        674,675,1186,1246,
        675,677,1186,1247,
        677,678,1186,1248,
        678,679,1186,1247,
        679,680,1181,1244,
        680,681,1181,1253,
        681,682,1185,1254,
        682,683,1186,1254,
        683,684,1185,1256,
        684,685,1180,1258,
        685,686,1180,1270,
        686,687,1180,1272,
        687,688,1179,1275,
        688,689,1176,1277,
        689,696,1174,1278,
        696,699,1177,1278,
        699,700,1175,1278,
        700,702,1172,1278,
        702,703,1172,1277,
        703,704,1175,1276,
        704,706,1168,1275,
        706,707,1167,1275,
        707,708,1166,1271,
        708,712,1166,1267,
        711,712,1336,1349,
        712,713,1165,1255,
        712,713,1323,1350,
        713,714,1163,1255,
        713,714,1323,1350,
        714,715,1162,1255,
        714,715,1323,1350,
        715,716,1162,1255,
        715,716,1323,1351,
        716,717,1162,1255,
        716,717,1319,1353,
        717,718,1162,1256,
        717,718,1319,1354,
        718,719,1160,1259,
        718,719,1315,1353,
        719,720,1160,1259,
        719,720,1315,1354,
        720,721,1160,1259,
        720,721,1315,1354,
        721,722,1160,1259,
        721,722,1315,1354,
        722,723,1160,1259,
        722,723,1315,1354,
        723,724,1160,1259,
        723,724,1315,1354,
        724,725,1157,1260,
        724,725,1315,1354,
        725,726,1156,1260,
        725,726,1315,1354,
        726,727,1156,1260,
        726,727,1315,1354,
        727,728,1156,1260,
        727,728,1315,1354,
        728,729,1156,1260,
        728,729,1315,1354,
        729,730,1156,1260,
        729,730,1315,1353,
        730,731,1156,1261,
        730,731,1315,1353,
        731,732,1152,1262,
        731,732,1316,1358,
        732,733,1152,1262,
        732,733,1316,1358,
        733,734,1152,1262,
        733,734,1317,1358,
        734,735,1152,1262,
        734,735,1316,1358,
        735,736,1152,1263,
        735,736,1316,1358,
        736,737,1152,1265,
        736,737,1317,1358,
        737,738,1152,1265,
        737,738,1317,1358,
        738,739,1152,1266,
        738,739,1317,1358,
        739,740,1152,1267,
        739,740,1317,1358,
        740,741,1152,1268,
        740,741,1308,1358,
        741,742,1152,1268,
        741,742,1307,1358,
        742,743,1152,1277,
        742,743,1307,1358,
        743,744,1152,1280,
        743,744,1306,1358,
        744,745,1152,1280,
        744,745,1304,1358,
        745,746,1152,1280,
        745,746,1307,1358,
        746,747,1152,1280,
        746,747,1302,1358,
        747,748,1152,1289,
        747,748,1298,1358,
        748,749,1152,1289,
        748,749,1285,1358,
        749,750,1152,1281,
        749,750,1280,1358,
        750,751,1153,1361,
        751,752,1154,1361,
        752,756,1156,1361,
        756,757,1158,1361,
        757,758,1160,1361,
        758,759,1161,1361,
        759,760,1161,1328,
        759,760,1322,1361,
        760,761,1161,1325,
        760,761,1323,1361,
        761,762,1161,1312,
        761,762,1323,1361,
        762,763,1168,1307,
        762,763,1323,1361,
        763,764,1168,1302,
        763,764,1323,1361,
        764,765,1168,1297,
        764,765,1323,1361,
        765,766,1168,1293,
        765,766,1323,1361,
        766,767,1168,1280,
        766,767,1323,1361,
        767,768,1168,1280,
        767,768,1323,1361,
        768,769,1172,1273,
        768,769,1323,1358,
        769,770,1172,1270,
        769,770,1323,1357,
        770,771,1172,1270,
        770,771,1327,1357,
        771,772,1172,1270,
        771,772,1327,1357,
        772,773,1172,1277,
        772,773,1327,1352,
        773,774,1172,1275,
        773,774,1327,1348,
        774,775,1171,1274,
        774,775,1327,1348,
        775,776,1168,1251,
        775,776,1261,1272,
        775,776,1329,1348,
        776,777,1168,1252,
        776,777,1267,1270,
        776,777,1339,1351,
        777,778,1168,1251,
        777,778,1341,1348,
        778,779,1168,1251,
        778,779,1343,1345,
        779,780,1168,1251,
        780,781,1167,1251,
        781,782,1166,1252,
        782,784,1166,1255,
        784,787,1166,1256,
        787,788,1163,1256,
        788,790,1162,1256,
        790,791,1162,1202,
        790,791,1200,1256,
        791,792,1162,1202,
        791,792,1201,1256,
        792,793,1161,1202,
        792,793,1222,1256,
        793,794,1159,1200,
        793,794,1224,1256,
        794,795,1159,1200,
        794,795,1225,1256,
        795,796,1159,1198,
        795,796,1224,1255,
        796,797,1159,1198,
        796,797,1224,1255,
        797,798,1159,1198,
        797,798,1224,1255,
        798,799,1159,1198,
        798,799,1224,1255,
        799,800,1157,1201,
        799,800,1224,1255,
        800,801,1155,1193,
        800,801,1224,1255,
        801,802,1155,1193,
        801,802,1224,1255,
        802,803,1155,1193,
        802,803,1224,1255,
        803,804,1155,1193,
        803,804,1224,1255,
        804,805,1155,1193,
        804,805,1224,1255,
        805,806,1152,1190,
        805,806,1224,1255,
        806,807,1151,1189,
        806,807,1224,1255,
        807,808,1151,1189,
        807,808,1224,1255,
        808,809,1151,1188,
        808,809,1224,1255,
        809,810,1151,1188,
        809,810,1224,1255,
        810,811,1151,1188,
        810,811,1224,1255,
        811,812,1151,1189,
        811,812,1224,1259,
        812,813,1151,1192,
        812,813,1224,1262,
        813,814,1151,1193,
        813,814,1224,1265,
        814,815,1151,1193,
        814,815,1224,1265,
        815,816,1151,1193,
        815,816,1224,1265,
        816,817,1151,1193,
        816,817,1224,1265,
        817,818,1151,1193,
        817,818,1224,1265,
        818,819,1151,1193,
        818,819,1223,1265,
        819,820,1151,1193,
        819,820,1223,1265,
        820,821,1151,1193,
        820,821,1223,1265,
        821,822,1151,1193,
        821,822,1223,1265,
        822,823,1151,1193,
        822,823,1223,1265,
        823,824,1151,1193,
        823,824,1223,1265,
        824,825,1151,1193,
        824,825,1223,1265,
        825,826,1151,1193,
        825,826,1223,1265,
        826,827,1151,1193,
        826,827,1223,1265,
        827,828,1151,1193,
        827,828,1224,1265,
        828,829,1151,1193,
        828,829,1224,1265,
        829,830,1152,1191,
        829,830,1225,1265,
        830,831,1155,1188,
        830,831,1229,1265,
        831,832,1155,1188,
        831,832,1229,1265,
        832,833,1155,1188,
        832,833,1229,1261,
        833,834,1155,1188,
        833,834,1229,1261,
        834,835,1159,1185,
        834,835,1230,1261,
        835,836,1155,1192,
        835,836,1231,1264,
        836,837,1169,1191,
        836,837,1239,1263,
        837,838,1183,1190,
        837,838,1255,1262
    };
    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        mesh.Clear(); if (!sprite) return;
        Rect rect = GetPixelAdjustedRect(); Vector4 uv = DataUtility.GetOuterUV(sprite);
        for (int i = 0; i < Spans.Length; i += 4)
        {
            float left = Spans[i+2] / 1672f, right = Spans[i+3] / 1672f;
            float bottom = 1 - Spans[i+1] / 941f, top = 1 - Spans[i] / 941f;
            int start = mesh.currentVertCount;
            Add(mesh, rect, uv, left, bottom); Add(mesh, rect, uv, left, top);
            Add(mesh, rect, uv, right, top); Add(mesh, rect, uv, right, bottom);
            mesh.AddTriangle(start, start+1, start+2); mesh.AddTriangle(start+2, start+3, start);
        }
    }
    private void Add(VertexHelper mesh, Rect rect, Vector4 uv, float x, float y) =>
        mesh.AddVert(new Vector3(rect.xMin + rect.width*x, rect.yMin + rect.height*y), color,
            new Vector2(Mathf.Lerp(uv.x, uv.z, x), Mathf.Lerp(uv.y, uv.w, y)));
}
