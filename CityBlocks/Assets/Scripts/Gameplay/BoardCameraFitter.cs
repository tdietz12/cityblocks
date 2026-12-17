using UnityEngine;

namespace Gameplay
{
    public static class BoardCameraFitter
    {
        // Fit the board and the queue while keeping the scene's existing camera angle.
        public static void Fit(Camera camera, int columns, int rows, Vector3 worldOffset, float cellSize = 1f)
        {
            if (camera == null) return;
            BoardCameraFeedback feedback = camera.GetComponent<BoardCameraFeedback>();
            if (feedback != null) feedback.ResetFeedback();

            Vector3 center = worldOffset + new Vector3((columns - 1) * 0.5f,
                1f, (rows - 3) * 0.5f) * cellSize;
            float tangentVertical = Mathf.Tan(camera.fieldOfView * Mathf.Deg2Rad * 0.5f);
            float tangentHorizontal = tangentVertical * camera.aspect;
            float cellHalfExtent = 0.45f * cellSize;
            const float horizontalViewFraction = 0.78f;
            float distance = camera.nearClipPlane + cellSize;

            foreach (float x in new[] { worldOffset.x - cellHalfExtent,
                worldOffset.x + (columns - 1f) * cellSize + cellHalfExtent })
            foreach (float z in new[] { worldOffset.z - cellHalfExtent,
                worldOffset.z + (rows - 1f) * cellSize + cellHalfExtent })
            {
                Vector3 offset = new Vector3(x, worldOffset.y, z) - center;
                float right = Mathf.Abs(Vector3.Dot(camera.transform.right, offset));
                float forward = Vector3.Dot(camera.transform.forward, offset);
                distance = Mathf.Max(distance,
                    right / (tangentHorizontal * horizontalViewFraction) - forward);
            }

            const float verticalViewFraction = 0.74f;
            foreach (float y in new[] { worldOffset.y, worldOffset.y + 2.5f * cellSize })
            foreach (float z in new[] { worldOffset.z - 2f * cellSize,
                worldOffset.z + (rows + 0.05f) * cellSize })
            {
                Vector3 offset = new Vector3(center.x, y, z) - center;
                float up = Mathf.Abs(Vector3.Dot(camera.transform.up, offset));
                float forward = Vector3.Dot(camera.transform.forward, offset);
                distance = Mathf.Max(distance,
                    up / (tangentVertical * verticalViewFraction) - forward);
            }

            camera.transform.position = center - camera.transform.forward * distance;
            if (feedback != null) feedback.CaptureDefaultState();
        }
    }
}
