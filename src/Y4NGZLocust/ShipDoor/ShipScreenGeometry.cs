namespace Y4NGZLocust.ShipDoor
{
    // The vanilla monitor wall's two big screens and the crawl-out pose in the ship. MonitorWall/Cube.001's mesh is not
    // readable at run time, so its screen faces are copied here in the mesh's local space; the way-out check guards them.
    internal static class ShipScreenGeometry
    {
        internal const int MapSubmesh = 1;   // vanilla MonitorWall/Cube.001: CameraMonitorScript.materialIndex = 1 (MapScreen.mat)
        internal const int SideSubmesh = 2;  // the big screen beside it (ShipScreen2Mat 1)
        internal const int ScreenVertices = 8;

        /// <summary>The overlay sits this far in front of each screen, along each vertex normal.</summary>
        internal const float PushMeters = 0.004f;

        /// <summary>The map screen's width over its height in metres; u runs across it, v up.</summary>
        internal const float MapAspect = 1.372f / 1.044f;

        // The map screen, submesh 1: mesh vertices 265-272 in this order. Positions and normals are xyz per vertex, uvs uv per
        // vertex, triangles local indices 0..7.
        internal static readonly float[] MapPositions =
        {
            0.0561f, -0.1838f, -0.6608f,   -0.0604f, -0.3978f, 0.3455f,   0.0561f, -0.1838f, 0.5362f,   -0.0604f, -0.3978f, -0.4701f,
            -0.2074f, -1.7348f, -0.6608f,  -0.2457f, -1.4885f, 0.3455f,   -0.2074f, -1.7348f, 0.5363f,  -0.2457f, -1.4885f, -0.4701f,
        };

        internal static readonly float[] MapNormals =
        {
            -0.922f, 0.344f, -0.176f,   -0.947f, 0.283f, 0.153f,   -0.922f, 0.344f, 0.176f,   -0.947f, 0.283f, -0.153f,
            -0.985f, -0.019f, -0.173f,  -0.987f, 0.049f, 0.154f,   -0.985f, -0.019f, 0.173f,  -0.987f, 0.049f, -0.154f,
        };

        internal static readonly float[] MapUvs =
        {
            1f, 0f,   0.8535f, 0.8408f,   1f, 1f,   0.8535f, 0.1593f,
            0f, 0f,   0.1501f, 0.8408f,   0f, 1f,   0.1501f, 0.1593f,
        };

        internal static readonly int[] MapTriangles = { 0, 1, 2, 0, 3, 1, 4, 3, 0, 2, 1, 5, 3, 5, 1, 2, 5, 6, 6, 7, 4, 4, 7, 3, 6, 5, 7, 3, 7, 5 };

        // The side screen, submesh 2: mesh vertices 273-280 in this order. Its normals were measured to two decimals; normalise them before use.
        internal static readonly float[] SidePositions =
        {
            0.0375f, 0.1865f, -0.6608f,    0.0375f, 0.1865f, 0.5362f,    -0.1035f, 0.3853f, 0.3455f,   -0.1035f, 0.3853f, -0.4701f,
            -0.4048f, 1.6753f, -0.6608f,   -0.4145f, 1.4319f, 0.3455f,   -0.4048f, 1.6753f, 0.5362f,   -0.4145f, 1.4319f, -0.4701f,
        };

        internal static readonly float[] SideNormals =
        {
            -0.87f, -0.45f, -0.18f,   -0.87f, -0.45f, 0.18f,   -0.91f, -0.39f, 0.15f,   -0.91f, -0.39f, -0.15f,
            -0.98f, -0.10f, -0.18f,   -0.97f, -0.16f, 0.15f,   -0.98f, -0.10f, 0.18f,   -0.97f, -0.16f, -0.15f,
        };

        internal static readonly float[] SideUvs =
        {
            0f, 0f,   0f, 1f,   0.1486f, 0.8408f,   0.1486f, 0.1593f,
            1f, 0f,   0.8516f, 0.8408f,   1f, 1f,   0.8516f, 0.1593f,
        };

        internal static readonly int[] SideTriangles = { 0, 1, 2, 0, 2, 3, 4, 0, 3, 1, 5, 2, 3, 2, 5, 1, 6, 5, 6, 4, 7, 4, 3, 7, 6, 7, 5, 3, 5, 7 };

        // The crawl-out pose in the ship's local space (StartOfRound.elevatorTransform, HangarShip, authored at world
        // (1.271, 0.278, -7.5) with no rotation and at that pose when landed). Vertical climb-down (2.05 m -> 0 m) is
        // baked into L1's elevated TvExit clip, so DropY is 0: the start root (EndRoot - Drop = (9.796, -0.042, -7.112))
        // sits on the ship floor height under the map screen, placing the clip's screen plane at the map screen face and
        // its initial head (y = 2.25 m) within 0.10 m of the map screen centre. A horizontal forward glide across the
        // 1.21 m control desk (f=62..152) brings the Locust cleanly onto the proven ship floor NavMesh stand point
        // (world (8.987, 0.236, -14.885), 0.50 m clear of the desk front edge) without desk clipping.
        internal const float EndRootX = 8.795f;
        internal const float EndRootY = -0.042f;
        internal const float EndRootZ = -7.169f;
        internal const float DropX = -1.001f;
        internal const float DropY = 0f;
        internal const float DropZ = -0.057f;
        internal const float Yaw = 258.69f;

        /// <summary>The vanilla monitor wall the overlay copies: at least three submeshes, the map screen in slot 1, and 8 vertices in submeshes 1 and 2.</summary>
        internal static bool Matches(int subMeshCount, int materialIndex, int mapVertices, int sideVertices)
        {
            return subMeshCount > SideSubmesh && materialIndex == MapSubmesh
                && mapVertices == ScreenVertices && sideVertices == ScreenVertices;
        }

        /// <summary>
        /// The centred crop that fills the map screen with a width x height picture without stretching, as a texture scale
        /// and offset. A wider picture keeps its middle MapAspect / aspect across, a taller one its middle aspect / MapAspect
        /// up; a zero or negative size gives scale 1, offset 0.
        /// </summary>
        internal static void PictureCrop(int width, int height, out float scaleU, out float scaleV, out float offsetU, out float offsetV)
        {
            scaleU = 1f;
            scaleV = 1f;
            offsetU = 0f;
            offsetV = 0f;
            if (width <= 0 || height <= 0)
                return;

            float aspect = (float)width / height;
            if (aspect > MapAspect)
            {
                scaleU = MapAspect / aspect;
                offsetU = (1f - scaleU) / 2f;
            }
            else if (aspect < MapAspect)
            {
                scaleV = aspect / MapAspect;
                offsetV = (1f - scaleV) / 2f;
            }
        }
    }
}
