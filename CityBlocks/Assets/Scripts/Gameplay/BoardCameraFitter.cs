using UnityEngine;

namespace Gameplay
{
    public static class BoardCameraFitter
    {
        // Fit the board and the queue while keeping the scene's existing camera angle.
        public static void Fit(Camera camera, int columns, int rows, Vector3 worldOffset)
        {
            if (camera == null) return;
            BoardCameraFeedback feedback = camera.GetComponent<BoardCameraFeedback>();
            if (feedback != null) feedback.ResetFeedback();

            Vector3 center= new Vector3(worldOffset.x + (columns - 1) * 0.5f,
                worldOffset.y + 1f, worldOffset.z + (rows - 3) * 0.5f);
            float tangentVertical = Mathf.Tan(camera.fieldOfView * Mathf.Deg2Rad * 0.5f);
            float tangentHorizontal = tangentVertical * camera.aspect;
            // Cells are 0.9 units wide. Fit their ground-plane corners, not a
            // padded volume above the board: elevated points exaggerate the width
            // in perspective and unnecessarily push the camera away.
            const float cellHalfExtent = 0.45f;
            const float horizontalViewFraction = 0.92f; // 4% per side, including merge-zoom clearance.
            float distance = camera.nearClipPlane + 1f;

            foreach (float x in new[] { worldOffset.x - cellHalfExtent,
                worldOffset.x + columns - 1f + cellHalfExtent })
            foreach (float z in new[] { worldOffset.z - cellHalfExtent,
                worldOffset.z + rows - 1f + cellHalfExtent })
            {
                Vector3 offset = new Vector3(x, worldOffset.y, z) - center;
                float right = Mathf.Abs(Vector3.Dot(camera.transform.right, offset));
                float forward = Vector3.Dot(camera.transform.forward, offset);
                distance = Mathf.Max(distance,
                    right / (tangentHorizontal * horizontalViewFraction) - forward);
            }

            // Keep the existing board/queue vertical clearance on tall boards or
            // wider screens, without using that padded volume to fit the width.
            const float verticalViewFraction = 0.82f;
            foreach (float y in new[] { worldOffset.y, worldOffset.y + 2.5f })
            foreach (float z in new[] { worldOffset.z - 2f, worldOffset.z + rows + 0.05f })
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
