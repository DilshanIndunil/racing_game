using System;
using UnityEngine;

namespace RacingGame
{
    [Serializable]
    public class RivalCarModelEntry
    {
        public string RacerName = "RIVAL";
        public GameObject CarModelPrefab;
        public Color MinimapColor = Color.cyan;
        public float TargetLength = 4.55f;
        public float ExtraYawOffset = 0f;
        public float VerticalOffset = 0f;
        public bool AnimateDetectedWheels = true;
        public bool EnhanceImportedMaterials = true;
    }

    /// <summary>
    /// Holds the custom 3D car model prefabs and alignment settings for the Player car
    /// and the 3 AI Rival cars. Stored in Assets/Resources/PlayerCarModelConfig.asset
    /// so it works seamlessly in both Editor Play Mode and standalone Builds.
    /// </summary>
    [CreateAssetMenu(fileName = "PlayerCarModelConfig", menuName = "Racing Game/Player Car Model Config")]
    public class PlayerCarModelConfig : ScriptableObject
    {
        [Header("Player Car 3D Model (BMW M4 CSL)")]
        public GameObject CarModelPrefab;

        [Header("Player Auto-Fit & Orientation")]
        [Tooltip("Target bumper-to-bumper length in meters (default 4.55m fits track & collider).")]
        public float TargetLength = 4.55f;

        [Tooltip("Extra manual Y-axis rotation (degrees) if needed. Leave 0 for automatic front/rear detection.")]
        public float ExtraYawOffset = 0f;

        [Tooltip("Vertical fine-tuning offset in meters.")]
        public float VerticalOffset = 0f;

        [Header("Player Features")]
        public bool AnimateDetectedWheels = true;
        public bool EnhanceImportedMaterials = true;

        [Header("Player BMW Paint Color")]
        [Tooltip("Main exterior paint color (default: BMW M4 CSL Frozen Brooklyn Grey Metallic).")]
        public Color BodyPaintColor = new Color(0.43f, 0.46f, 0.50f, 1f);

        [Header("AI Rival 3D Car Models")]
        public RivalCarModelEntry[] RivalCars;
    }
}
