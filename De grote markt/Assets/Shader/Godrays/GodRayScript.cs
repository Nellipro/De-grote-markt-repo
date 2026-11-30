using System.Collections.Generic;
using UnityEngine;

public class VRGodRayController : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private Light directionalLight;
    [SerializeField] private Transform vrCamera;
    [SerializeField] private Mesh beamMesh;
    [SerializeField] private Material beamMaterial;

    [Header("Spawn Settings")]
    [SerializeField] private int beamCount = 15;
    [SerializeField] private Vector3 areaSize = new Vector3(20f, 10f, 20f);
    [SerializeField] private Vector2 widthRange = new Vector2(1.5f, 4f);
    [SerializeField] private float beamLength = 15f;

    [Header("VR Comfort Fade")]
    [SerializeField] private float nearFadeDistance = 2.5f;
    [SerializeField] private float maxAlpha = 0.25f;

    private readonly List<Transform> _beams = new List<Transform>();
    private readonly List<MaterialPropertyBlock> _propBlocks = new List<MaterialPropertyBlock>();
    private readonly List<MeshRenderer> _renderers = new List<MeshRenderer>();
    private static readonly int ColorID = Shader.PropertyToID("_BaseColor");

    protected virtual void Start()
    {
        if (vrCamera == null && Camera.main != null)
        {
            vrCamera = Camera.main.transform;
        }

        SpawnBeams();
        AlignBeamsToLight();
    }

    protected virtual void Update()
    {
        if (directionalLight != null)
        {
            AlignBeamsToLight();
        }

        UpdateVRCameraFade();
    }

    protected virtual void SpawnBeams()
    {
        for (int i = 0; i < beamCount; i++)
        {
            GameObject beamObj = new GameObject($"GodRay_Beam_{i}");
            beamObj.transform.SetParent(transform);

            Vector3 randomOffset = new Vector3(
                Random.Range(-areaSize.x * 0.5f, areaSize.x * 0.5f),
                Random.Range(-areaSize.y * 0.5f, areaSize.y * 0.5f),
                Random.Range(-areaSize.z * 0.5f, areaSize.z * 0.5f)
            );
            beamObj.transform.localPosition = randomOffset;

            float width = Random.Range(widthRange.x, widthRange.y);
            beamObj.transform.localScale = new Vector3(width, beamLength, width);

            MeshFilter filter = beamObj.AddComponent<MeshFilter>();
            filter.sharedMesh = beamMesh;

            MeshRenderer renderer = beamObj.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = beamMaterial;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;

            _beams.Add(beamObj.transform);
            _renderers.Add(renderer);
            _propBlocks.Add(new MaterialPropertyBlock());
        }
    }

    protected virtual void AlignBeamsToLight()
    {
        if (directionalLight == null) return;

        Quaternion lightRotation = Quaternion.FromToRotation(Vector3.down, directionalLight.transform.forward);

        for (int i = 0; i < _beams.Count; i++)
        {
            _beams[i].rotation = lightRotation;
        }
    }

    protected virtual void UpdateVRCameraFade()
    {
        if (vrCamera == null) return;

        Color baseColor = directionalLight != null ? directionalLight.color : Color.white;

        for (int i = 0; i < _beams.Count; i++)
        {
            float dist = Vector3.Distance(vrCamera.position, _beams[i].position);
            float fade = Mathf.Clamp01((dist - 0.5f) / nearFadeDistance);

            Color finalColor = baseColor;
            finalColor.a = maxAlpha * fade;

            _propBlocks[i].SetColor(ColorID, finalColor);
            _renderers[i].SetPropertyBlock(_propBlocks[i]);
        }
    }
}