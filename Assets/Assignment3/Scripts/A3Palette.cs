using UnityEngine;

namespace A3
{
    // Colour palette for the generated low-poly world. Each colour is one 1x1 cell of an 8x8 texture
    // (A3_Palette.png); meshes pick a colour by pointing their UVs at the cell.
    public static class A3Palette
    {
        public const int Size = 8;

        public const int Grass = 0, GrassDark = 1, FieldYellow = 2, FieldBrown = 3, FieldGreen = 4, Asphalt = 5, Concrete = 6,
            WallWhite = 7, WallCream = 8, WallPeach = 9, WallBlue = 10, WallYellow = 11,
            RoofRed = 12, RoofGrey = 13, RoofBrown = 14, RoofBlue = 15,
            Leaf = 16, Leaf2 = 17, Trunk = 18, Water = 19, Apartment = 20, Window = 21, WindowLit = 22, RoadLine = 23, FieldOlive = 24, Rock = 25, Sand = 26, Snow = 27;

        public static readonly Color[] Colors =
        {
            new Color(0.42f, 0.58f, 0.28f), // Grass
            new Color(0.31f, 0.46f, 0.21f), // GrassDark
            new Color(0.80f, 0.72f, 0.40f), // FieldYellow
            new Color(0.55f, 0.43f, 0.29f), // FieldBrown
            new Color(0.52f, 0.68f, 0.30f), // FieldGreen
            new Color(0.24f, 0.24f, 0.26f), // Asphalt
            new Color(0.62f, 0.62f, 0.60f), // Concrete
            new Color(0.92f, 0.90f, 0.85f), // WallWhite
            new Color(0.93f, 0.85f, 0.68f), // WallCream
            new Color(0.88f, 0.70f, 0.58f), // WallPeach
            new Color(0.66f, 0.72f, 0.80f), // WallBlue
            new Color(0.94f, 0.87f, 0.56f), // WallYellow
            new Color(0.66f, 0.24f, 0.18f), // RoofRed
            new Color(0.30f, 0.30f, 0.33f), // RoofGrey
            new Color(0.47f, 0.30f, 0.20f), // RoofBrown
            new Color(0.36f, 0.42f, 0.50f), // RoofBlue
            new Color(0.22f, 0.43f, 0.19f), // Leaf
            new Color(0.32f, 0.52f, 0.23f), // Leaf2
            new Color(0.38f, 0.26f, 0.17f), // Trunk
            new Color(0.25f, 0.45f, 0.60f), // Water
            new Color(0.74f, 0.74f, 0.76f), // Apartment
            new Color(0.18f, 0.22f, 0.28f), // Window
            new Color(1.00f, 0.82f, 0.48f), // WindowLit (glows)
            new Color(0.92f, 0.92f, 0.88f), // RoadLine
            new Color(0.62f, 0.62f, 0.33f), // FieldOlive
            new Color(0.47f, 0.45f, 0.42f), // Rock
            new Color(0.82f, 0.76f, 0.56f), // Sand
            new Color(0.93f, 0.95f, 0.97f), // Snow
        };

        // Palette texture built from the colours above (so new colours never need the asset regenerated).
        public static Texture2D MakeTexture()
        {
            var t = new Texture2D(Size, Size, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            for (int i = 0; i < Size * Size; i++) t.SetPixel(i % Size, i / Size, i < Colors.Length ? Colors[i] : Color.gray);
            t.Apply();
            return t;
        }

        public static Vector2 UV(int i) => new Vector2(((i % Size) + 0.5f) / Size, ((i / Size) + 0.5f) / Size);
    }
}
