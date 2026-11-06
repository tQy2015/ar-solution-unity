using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

namespace ARSolution
{
    /// <summary>
    /// ARKit Object Detection（.arobjectスキャン→自動認識）で対象物が見つかったら、
    /// ARAnchorでワールド座標に固定した上でARコンテンツをInstantiateする。手動アラインメント(CalibrationController)の後継。
    /// 認識方式の決定経緯は docs/AR_CALIBRATION_ARCHITECTURE.md「認識方式の決定変更」参照。
    /// Step D（座標固定）: 認識Poseへ直接コンテンツを置くだけだとiPad移動時のドリフトに弱いため、
    /// 認識位置に空GameObject+ARAnchorを生成し、コンテンツをAnchorの子にする
    /// （docs/UNITY_AR_BUILD_RUNBOOK.md §9 Step D）。
    /// ARAnchorManager.AttachAnchor(ARPlane, Pose) はARPlane専用のオーバーロードしか存在せず
    /// ARTrackedObjectには使えないため、AddComponent&lt;ARAnchor&gt;()で直接アンカーを作る
    /// （このAR Foundationバージョンでは旧`ARAnchorManager.AddAnchor(Pose)`自体が非推奨化されており、
    /// Obsolete属性の指示どおりAddComponent&lt;ARAnchor&gt;()が正式な代替手段）。
    ///
    /// contentOffset について: ARKit Object Detectionの検知座標は、スキャン対象の見た目の中心ではなく
    /// スキャン時にScanningAppが記録した「参照オブジェクトの原点」（既定ではバウンディングボックスの底面中心）。
    /// そのため対象物ごとに検知座標と見た目中心のズレ量が異なり、コード側で自動補正する手段はAR Foundation側に
    /// 存在しない（ARReferenceObjectのcenter/extentはAR Foundation 5.2.2では非公開）。対象を切り替えるたびに
    /// 学生がInspectorで実測して調整することを想定している。
    /// </summary>
    [RequireComponent(typeof(ARTrackedObjectManager))]
    [RequireComponent(typeof(ARAnchorManager))]
    public class ObjectDetectionSpawner : MonoBehaviour
    {
        [System.Serializable]
        public class ModelDefinition
        {
            [Tooltip("設定保存時にも使う一意なID。変更すると保存済み設定との対応が切れる。")]
            public string id;
            public string label;
            public GameObject prefab;
            public Vector3 defaultOffset;
            public Vector3 defaultScale = Vector3.one;
            public Vector3 defaultEulerRotation;
        }

        [SerializeField] private GameObject contentPrefab;
        [SerializeField] private bool removeContentWhenLost = false;
        [SerializeField]
        [Tooltip("検知座標（スキャン原点）からコンテンツ表示位置までのローカルオフセット。" +
                 "スキャン原点は対象の見た目中心と一致しないため、対象ごとに実機で見ながら調整する。")]
        private Vector3 contentOffset = Vector3.zero;
        [Header("Administrator model catalogue")]
        [SerializeField] private ModelDefinition[] modelDefinitions;
        [SerializeField] private string selectedModelId;

        private ARTrackedObjectManager _trackedObjectManager;
        private readonly Dictionary<TrackableId, GameObject> _spawnedContent = new();
        private readonly Dictionary<TrackableId, ARAnchor> _spawnedAnchors = new();
        private readonly Dictionary<TrackableId, GameObject> _axisGuides = new();
        private readonly Dictionary<string, Vector3> _runtimeOffsets = new();
        private readonly Dictionary<string, float> _runtimeScaleMultipliers = new();
        private readonly Dictionary<string, Vector3> _runtimeEulerRotations = new();
        private bool _axisGuidesVisible;

        // マーカー（検知対象物）単位の補正層。anchorとcontentの間に挟むTransformで、
        // 「ワールド座標→マーカー座標→モデル座標」の3層のうちマーカー座標の実体。
        private readonly Dictionary<TrackableId, Transform> _markerCorrections = new();
        private readonly Dictionary<TrackableId, string> _anchorMarkerNames = new();
        private readonly Dictionary<string, Vector3> _markerOffsets = new();
        private readonly Dictionary<string, Vector3> _markerEulerRotations = new();
        private readonly List<string> _detectedMarkerNames = new();
        private string _selectedMarkerName;
        private bool _axisGuideUsesMarkerFrame = true;

        // 仮表示（プレビュー）: 実際の検知を待たずに、押した瞬間のARカメラ前方にモデルを仮配置する。
        // 実ARAnchorは使わない独立したTransformで、検知済みアンカーの集合には含めない。
        private GameObject _previewRoot;
        private GameObject _previewContent;
        private GameObject _previewGuide;

        public bool IsPreviewActive => _previewRoot != null;

        public IReadOnlyList<ModelDefinition> ModelDefinitions => modelDefinitions;
        public string SelectedModelId => GetSelectedModel().id;
        public Vector3 CurrentLocalOffset => GetOffset(SelectedModelId);
        public float CurrentScaleMultiplier => GetScaleMultiplier(SelectedModelId);
        public Vector3 CurrentLocalEulerRotation => GetEulerRotation(SelectedModelId);

        /// <summary>セッション中に実際に検知済みのマーカー（参照オブジェクト）名。未検知のものは含まない。</summary>
        public IReadOnlyList<string> DetectedMarkerNames => _detectedMarkerNames;
        public string SelectedMarkerName => _selectedMarkerName;
        public Vector3 CurrentMarkerLocalOffset => GetMarkerOffset(_selectedMarkerName);
        public Vector3 CurrentMarkerLocalEulerRotation => GetMarkerRotation(_selectedMarkerName);

        private void Awake()
        {
            _trackedObjectManager = GetComponent<ARTrackedObjectManager>();
            EnsureModelDefinitions();
        }

        private void OnEnable()
        {
            _trackedObjectManager.trackedObjectsChanged += OnTrackedObjectsChanged;
        }

        private void OnDisable()
        {
            _trackedObjectManager.trackedObjectsChanged -= OnTrackedObjectsChanged;
        }

        private void OnTrackedObjectsChanged(ARTrackedObjectsChangedEventArgs args)
        {
            foreach (var trackedObject in args.added)
            {
                Spawn(trackedObject);
            }

            foreach (var trackedObject in args.updated)
            {
                if (_spawnedContent.TryGetValue(trackedObject.trackableId, out var content))
                {
                    // 位置追従はARAnchorが担うため、ここではSetActiveのみ行う。
                    // Tracking直後は数フレームLimitedを経由することがあるため、
                    // Noneのときだけ隠す（Trackingでの厳密一致だと検出直後に消えてしまう）
                    content.SetActive(trackedObject.trackingState != TrackingState.None);
                }
            }

            foreach (var trackedObject in args.removed)
            {
                if (!removeContentWhenLost)
                {
                    // 保持モード: ワールド固定のAnchorはそのまま残し、コンテンツだけ非表示にする。
                    // 再検出時に同じtrackableIdでSpawnが呼ばれてもContainsKeyでスキップされ続けるため、
                    // ここではAnchor/Contentのどちらも破棄・キー削除しない。
                    if (_spawnedContent.TryGetValue(trackedObject.trackableId, out var content))
                    {
                        content.SetActive(false);
                    }
                    continue;
                }

                if (_spawnedAnchors.TryGetValue(trackedObject.trackableId, out var anchor))
                {
                    Destroy(anchor.gameObject); // content・AxisGuide・MarkerCorrectionはanchorの子なので道連れに破棄される
                    _spawnedAnchors.Remove(trackedObject.trackableId);
                }

                _spawnedContent.Remove(trackedObject.trackableId);
                _axisGuides.Remove(trackedObject.trackableId);
                _markerCorrections.Remove(trackedObject.trackableId);
                _anchorMarkerNames.Remove(trackedObject.trackableId);
            }
        }

        private void Spawn(ARTrackedObject trackedObject)
        {
            if (GetSelectedModel().prefab == null || _spawnedContent.ContainsKey(trackedObject.trackableId)) return;

            var markerName = trackedObject.referenceObject.name;

            var anchorGO = new GameObject($"ObjectAnchor_{markerName}");
            anchorGO.transform.SetPositionAndRotation(
                trackedObject.transform.position, trackedObject.transform.rotation);
            var anchor = anchorGO.AddComponent<ARAnchor>();

            _spawnedAnchors[trackedObject.trackableId] = anchor;
            _anchorMarkerNames[trackedObject.trackableId] = markerName;

            if (!_detectedMarkerNames.Contains(markerName))
            {
                _detectedMarkerNames.Add(markerName);
                if (string.IsNullOrEmpty(_selectedMarkerName)) _selectedMarkerName = markerName;
            }

            var markerCorrectionGO = new GameObject("MarkerCorrection");
            markerCorrectionGO.transform.SetParent(anchor.transform, false);
            markerCorrectionGO.transform.localPosition = GetMarkerOffset(markerName);
            markerCorrectionGO.transform.localRotation = Quaternion.Euler(GetMarkerRotation(markerName));
            _markerCorrections[trackedObject.trackableId] = markerCorrectionGO.transform;

            var content = InstantiateContent(markerCorrectionGO.transform);
            _spawnedContent[trackedObject.trackableId] = content;

            Debug.Log($"[ObjectDetectionSpawner] Detected '{trackedObject.referenceObject.name}' " +
                      $"anchor.trackableId={anchor.trackableId} at {anchor.transform.position} " +
                      $"(anchored, contentOffset={contentOffset}, contentLossyScale={content.transform.lossyScale}, " +
                      $"anchorLossyScale={anchor.transform.lossyScale})");

            // DEBUG（座標系ズレ仮説の検証用・原因判明後に削除）: H1(回転フレーム)・H7(pivot)判定に必要なログ。
            // 既存ログは位置のみでAnchorの回転・ワールド空間での実移動量・pivotと見た目中心のズレを
            // 出力していなかったため追加。挙動は変えない（ログのみ）
            var worldDelta = content.transform.position - anchor.transform.position;
            var renderers = content.GetComponentsInChildren<Renderer>();
            Bounds? combinedBounds = null;
            foreach (var r in renderers)
            {
                if (combinedBounds == null) combinedBounds = r.bounds;
                else combinedBounds.Value.Encapsulate(r.bounds);
            }
            var pivotToVisualCenter = combinedBounds.HasValue
                ? combinedBounds.Value.center - content.transform.position
                : Vector3.zero;

            Debug.Log($"[ObjectDetectionSpawner][DEBUG-coord] anchor.eulerAngles={anchor.transform.rotation.eulerAngles} " +
                      $"trackedObject.eulerAngles={trackedObject.transform.rotation.eulerAngles} " +
                      $"content.worldPosition={content.transform.position} worldDelta(content-anchor)={worldDelta} " +
                      $"boundsCenter={(combinedBounds.HasValue ? combinedBounds.Value.center.ToString() : "n/a")} " +
                      $"boundsSize={(combinedBounds.HasValue ? combinedBounds.Value.size.ToString() : "n/a")} " +
                      $"pivotToVisualCenter={pivotToVisualCenter}");

            if (_axisGuidesVisible) ShowAxisGuide(trackedObject.trackableId);
        }

        /// <summary>管理者モードが開いている間だけXYZガイドを表示する。</summary>
        public void SetAxisGuidesVisible(bool visible)
        {
            _axisGuidesVisible = visible;
            foreach (var id in new List<TrackableId>(_spawnedAnchors.Keys))
            {
                if (visible) ShowAxisGuide(id);
                else if (_axisGuides.TryGetValue(id, out var guide) && guide != null) guide.SetActive(false);
            }

            if (_previewRoot != null)
            {
                if (visible) ShowPreviewGuide();
                else if (_previewGuide != null) _previewGuide.SetActive(false);
            }
        }

        /// <summary>
        /// ガイドの基準座標を切り替える。true=マーカー座標（MarkerCorrection。マーカー調整中に使う）、
        /// false=モデル座標（content。モデル調整中に使う）。
        /// </summary>
        public void SetAxisGuideFrame(bool useMarkerFrame)
        {
            _axisGuideUsesMarkerFrame = useMarkerFrame;
            if (!_axisGuidesVisible) return;
            foreach (var id in new List<TrackableId>(_spawnedAnchors.Keys)) ShowAxisGuide(id);
            if (_previewRoot != null) ShowPreviewGuide();
        }

        /// <summary>
        /// 押した瞬間のARカメラ前方にモデルを仮配置する（実検知を待たずに確認できる仮表示）。
        /// 「対象=表示モデル」のときだけ呼ばれる想定。再度呼ぶとHidePreview()相当にトグルする側はUI側が判断する。
        /// </summary>
        public bool ShowPreview()
        {
            if (_previewRoot != null) return true;
            var arCamera = Camera.main;
            if (arCamera == null || GetSelectedModel().prefab == null) return false;

            _previewRoot = new GameObject("PreviewAnchor");
            const float previewDistance = 3f;
            // モデルの正面(+Z)が調整者側のカメラを向くよう、カメラ前方向きの逆(-forward)を正面にする
            _previewRoot.transform.SetPositionAndRotation(
                arCamera.transform.position + arCamera.transform.forward * previewDistance,
                Quaternion.LookRotation(-arCamera.transform.forward, Vector3.up));

            _previewContent = InstantiateContent(_previewRoot.transform);
            if (_axisGuidesVisible) ShowPreviewGuide();
            return true;
        }

        public void HidePreview()
        {
            if (_previewRoot != null) Destroy(_previewRoot);
            _previewRoot = null;
            _previewContent = null;
            _previewGuide = null; // _previewRootの子として道連れに破棄される
        }

        private void ShowPreviewGuide()
        {
            if (_previewRoot == null || _previewContent == null) return;
            var targetFrame = _axisGuideUsesMarkerFrame ? _previewRoot.transform : _previewContent.transform;

            if (_previewGuide == null)
            {
                _previewGuide = CreateAxisGuide(targetFrame);
            }
            else if (_previewGuide.transform.parent != targetFrame)
            {
                _previewGuide.transform.SetParent(targetFrame, false);
                _previewGuide.transform.localPosition = Vector3.zero;
                _previewGuide.transform.localRotation = Quaternion.identity;
            }
            _previewGuide.SetActive(true);
        }

        private void ShowAxisGuide(TrackableId id)
        {
            if (!_markerCorrections.TryGetValue(id, out var markerFrame) || markerFrame == null) return;
            if (!_spawnedContent.TryGetValue(id, out var content) || content == null) return;
            var targetFrame = _axisGuideUsesMarkerFrame ? markerFrame : content.transform;

            if (!_axisGuides.TryGetValue(id, out var guide) || guide == null)
            {
                guide = CreateAxisGuide(targetFrame);
                _axisGuides[id] = guide;
            }
            else if (guide.transform.parent != targetFrame)
            {
                guide.transform.SetParent(targetFrame, false);
                guide.transform.localPosition = Vector3.zero;
                guide.transform.localRotation = Quaternion.identity;
            }
            guide.SetActive(true);
        }

        private static GameObject CreateAxisGuide(Transform anchorTransform)
        {
            var root = new GameObject("AxisGuide");
            root.transform.SetParent(anchorTransform, false);
            CreateAxisGuideBar(root.transform, Vector3.right, Color.red, "X");
            CreateAxisGuideBar(root.transform, Vector3.up, Color.green, "Y");
            CreateAxisGuideBar(root.transform, Vector3.forward, Color.blue, "Z");
            return root;
        }

        private static void CreateAxisGuideBar(Transform parent, Vector3 axis, Color color, string axisName)
        {
            const float halfLength = 1.5f; // 旧0.3mの片方向から10倍(3m)・原点から+/-両方向に伸ばすため半分の1.5m
            const float thickness = 0.004f;
            var bar = GameObject.CreatePrimitive(PrimitiveType.Cube);
            bar.name = $"AxisGuide_{axisName}";
            bar.transform.SetParent(parent, false);
            bar.transform.localPosition = Vector3.zero; // 原点中心（+/-双方向に伸びる）
            bar.transform.localScale = Vector3.one * thickness + axis * (halfLength * 2f - thickness);
            bar.GetComponent<Renderer>().material.color = color;
            Destroy(bar.GetComponent<Collider>());
        }

        /// <summary>管理画面から表示モデルを切り替える。検出済みの全アンカー・仮表示中のプレビューに即時反映する。</summary>
        public bool SelectModel(string modelId)
        {
            EnsureModelDefinitions();
            if (!modelDefinitions.Any(model => model.id == modelId && model.prefab != null))
                return false;

            selectedModelId = modelId;
            foreach (var pair in _spawnedAnchors)
            {
                if (_spawnedContent.TryGetValue(pair.Key, out var oldContent) && oldContent != null)
                    Destroy(oldContent);
                if (!_markerCorrections.TryGetValue(pair.Key, out var markerFrame) || markerFrame == null) continue;
                _spawnedContent[pair.Key] = InstantiateContent(markerFrame);
                if (_axisGuidesVisible && !_axisGuideUsesMarkerFrame) ShowAxisGuide(pair.Key);
            }

            if (_previewContent != null)
            {
                Destroy(_previewContent);
                _previewContent = InstantiateContent(_previewRoot.transform);
                if (_axisGuidesVisible) ShowPreviewGuide();
            }
            return true;
        }

        /// <summary>実際に検出済みのcontentに加え、仮表示中のプレビューcontentも含めて列挙する。</summary>
        private IEnumerable<Transform> AllModelContentTransforms()
        {
            foreach (var content in _spawnedContent.Values)
                if (content != null) yield return content.transform;
            if (_previewContent != null) yield return _previewContent.transform;
        }

        /// <summary>マーカー基準のローカル座標をメートル単位で移動する。</summary>
        public void NudgeLocalOffset(Vector3 metres)
        {
            var id = SelectedModelId;
            _runtimeOffsets[id] = GetOffset(id) + metres;
            foreach (var t in AllModelContentTransforms()) t.localPosition = _runtimeOffsets[id];
        }

        public void ResetCurrentModelOffset()
        {
            var model = GetSelectedModel();
            _runtimeOffsets[model.id] = model.defaultOffset;
            foreach (var t in AllModelContentTransforms()) t.localPosition = model.defaultOffset;
        }

        /// <summary>選択モデルを均一倍率で拡大・縮小する。0以下の倍率にはならない。</summary>
        public void NudgeUniformScale(float multiplierDelta)
        {
            var id = SelectedModelId;
            _runtimeScaleMultipliers[id] = Mathf.Max(0.01f, GetScaleMultiplier(id) + multiplierDelta);
            var scale = GetSelectedModel().defaultScale * _runtimeScaleMultipliers[id];
            foreach (var t in AllModelContentTransforms()) t.localScale = scale;
        }

        public void ResetCurrentModelScale()
        {
            var id = SelectedModelId;
            _runtimeScaleMultipliers[id] = 1f;
            var scale = GetSelectedModel().defaultScale;
            foreach (var t in AllModelContentTransforms()) t.localScale = scale;
        }

        /// <summary>選択モデルをマーカー基準のローカル軸で回転する（単位: 度）。</summary>
        public void NudgeLocalRotation(Vector3 degrees)
        {
            var id = SelectedModelId;
            _runtimeEulerRotations[id] = GetEulerRotation(id) + degrees;
            var rotation = Quaternion.Euler(_runtimeEulerRotations[id]);
            foreach (var t in AllModelContentTransforms()) t.localRotation = rotation;
        }

        public void ResetCurrentModelRotation()
        {
            var model = GetSelectedModel();
            _runtimeEulerRotations[model.id] = model.defaultEulerRotation;
            var rotation = Quaternion.Euler(model.defaultEulerRotation);
            foreach (var t in AllModelContentTransforms()) t.localRotation = rotation;
        }

        /// <summary>選択中マーカーをアンカー基準のローカル座標でメートル単位で移動する（マーカーの「正面」較正用）。</summary>
        public bool SelectMarker(string markerName)
        {
            if (!_detectedMarkerNames.Contains(markerName)) return false;
            _selectedMarkerName = markerName;
            return true;
        }

        public void NudgeMarkerOffset(Vector3 metres)
        {
            if (string.IsNullOrEmpty(_selectedMarkerName)) return;
            _markerOffsets[_selectedMarkerName] = GetMarkerOffset(_selectedMarkerName) + metres;
            ApplyMarkerCorrectionToAll(_selectedMarkerName);
        }

        public void ResetCurrentMarkerOffset()
        {
            if (string.IsNullOrEmpty(_selectedMarkerName)) return;
            _markerOffsets[_selectedMarkerName] = Vector3.zero;
            ApplyMarkerCorrectionToAll(_selectedMarkerName);
        }

        /// <summary>選択中マーカーの「正面」をアンカー基準のローカル軸で回転較正する（単位: 度）。</summary>
        public void NudgeMarkerRotation(Vector3 degrees)
        {
            if (string.IsNullOrEmpty(_selectedMarkerName)) return;
            _markerEulerRotations[_selectedMarkerName] = GetMarkerRotation(_selectedMarkerName) + degrees;
            ApplyMarkerCorrectionToAll(_selectedMarkerName);
        }

        public void ResetCurrentMarkerRotation()
        {
            if (string.IsNullOrEmpty(_selectedMarkerName)) return;
            _markerEulerRotations[_selectedMarkerName] = Vector3.zero;
            ApplyMarkerCorrectionToAll(_selectedMarkerName);
        }

        private void ApplyMarkerCorrectionToAll(string markerName)
        {
            var offset = GetMarkerOffset(markerName);
            var rotation = Quaternion.Euler(GetMarkerRotation(markerName));
            foreach (var pair in _anchorMarkerNames)
            {
                if (pair.Value != markerName) continue;
                if (!_markerCorrections.TryGetValue(pair.Key, out var correction) || correction == null) continue;
                correction.localPosition = offset;
                correction.localRotation = rotation;
            }
        }

        private Vector3 GetMarkerOffset(string markerName) =>
            !string.IsNullOrEmpty(markerName) && _markerOffsets.TryGetValue(markerName, out var v) ? v : Vector3.zero;

        private Vector3 GetMarkerRotation(string markerName) =>
            !string.IsNullOrEmpty(markerName) && _markerEulerRotations.TryGetValue(markerName, out var v) ? v : Vector3.zero;

        /// <summary>
        /// 現在の調整値（位置・スケール・回転）を選択中モデルの初期値として採用する。
        /// 実行中インスタンスの<see cref="ModelDefinition"/>を直接書き換えるため、Resetの基準もこの値に変わる。
        /// Unity Editor外（iPad実機ビルド等）では.unityアセットへの保存はできず、効果はアプリ終了まで。
        /// </summary>
        public void SetCurrentAdjustmentAsDefaultForSelectedModel()
        {
            var model = GetSelectedModel();
            model.defaultOffset = GetOffset(model.id);
            model.defaultScale *= GetScaleMultiplier(model.id);
            model.defaultEulerRotation = GetEulerRotation(model.id);
            _runtimeOffsets[model.id] = model.defaultOffset;
            _runtimeScaleMultipliers[model.id] = 1f;
            _runtimeEulerRotations[model.id] = model.defaultEulerRotation;
        }

        public ModelAdjustment[] CaptureModelAdjustments()
        {
            EnsureModelDefinitions();
            return modelDefinitions
                .Where(model => model != null && !string.IsNullOrEmpty(model.id))
                .Select(model => new ModelAdjustment
                {
                    modelId = model.id,
                    offset = GetOffset(model.id),
                    scaleMultiplier = GetScaleMultiplier(model.id),
                    eulerRotation = GetEulerRotation(model.id)
                })
                .ToArray();
        }

        public void ApplyModelOffsets(IEnumerable<ModelOffset> modelOffsets, string modelId)
        {
            EnsureModelDefinitions();
            foreach (var item in modelOffsets ?? Enumerable.Empty<ModelOffset>())
            {
                if (modelDefinitions.Any(model => model.id == item.modelId))
                    _runtimeOffsets[item.modelId] = item.offset;
            }
            SelectModel(modelId);
        }

        public void ApplyModelAdjustments(IEnumerable<ModelAdjustment> modelAdjustments, string modelId)
        {
            EnsureModelDefinitions();
            foreach (var item in modelAdjustments ?? Enumerable.Empty<ModelAdjustment>())
            {
                if (!modelDefinitions.Any(model => model.id == item.modelId)) continue;
                _runtimeOffsets[item.modelId] = item.offset;
                _runtimeScaleMultipliers[item.modelId] = Mathf.Max(0.01f, item.scaleMultiplier);
                _runtimeEulerRotations[item.modelId] = item.eulerRotation;
            }
            SelectModel(modelId);
        }

#if UNITY_EDITOR
        /// <summary>
        /// 「設定版を保存」で書き出したJSONをインスペクター経由で読み込む。
        /// ランタイムUIに読み込みボタンを増やす代わりにEditor専用の導線として用意（Play Mode中の確認用）。
        /// </summary>
        [ContextMenu("Load Saved Admin Version (JSON)...")]
        private void LoadSavedAdminVersionFromEditor()
        {
            var directory = AdminConfigurationStore.VersionsDirectory;
            var path = UnityEditor.EditorUtility.OpenFilePanel("設定版JSONを選択", directory, "json");
            if (string.IsNullOrEmpty(path)) return;

            var saved = AdminConfigurationStore.Load(path);
            if (saved?.offsets == null || string.IsNullOrEmpty(saved.selectedModelId))
            {
                Debug.LogError($"[ObjectDetectionSpawner] JSONの読み込みに失敗しました: {path}");
                return;
            }

            ApplyModelAdjustments(saved.offsets, saved.selectedModelId);
            Debug.Log($"[ObjectDetectionSpawner] 設定版を読み込みました: {System.IO.Path.GetFileName(path)}");
        }
#endif

        [System.Serializable]
        public struct ModelOffset
        {
            public string modelId;
            public Vector3 offset;
        }

        [System.Serializable]
        public struct ModelAdjustment
        {
            public string modelId;
            public Vector3 offset;
            public float scaleMultiplier;
            public Vector3 eulerRotation;
        }

        /// <summary>Editor setup用。既存の単一Prefab設定を複数モデル設定へ安全に移す。</summary>
        public void ConfigureModelDefinitions(ModelDefinition[] definitions, string initialModelId)
        {
            modelDefinitions = definitions;
            selectedModelId = initialModelId;
            _runtimeOffsets.Clear();
            _runtimeScaleMultipliers.Clear();
            _runtimeEulerRotations.Clear();
            EnsureModelDefinitions();
        }

        private GameObject InstantiateContent(Transform anchor)
        {
            var content = Instantiate(GetSelectedModel().prefab, anchor);
            content.transform.localPosition = CurrentLocalOffset;
            content.transform.localRotation = Quaternion.Euler(CurrentLocalEulerRotation);
            content.transform.localScale = GetSelectedModel().defaultScale * CurrentScaleMultiplier;
            return content;
        }

        private Vector3 GetOffset(string modelId)
        {
            EnsureModelDefinitions();
            if (_runtimeOffsets.TryGetValue(modelId, out var offset)) return offset;
            var model = modelDefinitions.First(definition => definition.id == modelId);
            return model.defaultOffset;
        }

        private float GetScaleMultiplier(string modelId)
        {
            return _runtimeScaleMultipliers.TryGetValue(modelId, out var multiplier) ? multiplier : 1f;
        }

        private Vector3 GetEulerRotation(string modelId)
        {
            if (_runtimeEulerRotations.TryGetValue(modelId, out var rotation)) return rotation;
            var model = modelDefinitions.First(definition => definition.id == modelId);
            return model.defaultEulerRotation;
        }

        private ModelDefinition GetSelectedModel()
        {
            EnsureModelDefinitions();
            return modelDefinitions.First(model => model.id == selectedModelId);
        }

        private void EnsureModelDefinitions()
        {
            if (modelDefinitions == null || modelDefinitions.Length == 0)
            {
                modelDefinitions = new[]
                {
                    new ModelDefinition
                    {
                        id = "legacy-content",
                        label = contentPrefab != null ? contentPrefab.name : "未設定モデル",
                        prefab = contentPrefab,
                        defaultOffset = contentOffset,
                        defaultScale = Vector3.one,
                        defaultEulerRotation = Vector3.zero
                    }
                };
            }

            modelDefinitions = modelDefinitions
                .Where(model => model != null && !string.IsNullOrEmpty(model.id))
                .ToArray();
            if (modelDefinitions.Length == 0)
                throw new System.InvalidOperationException("At least one administrator model definition is required.");
            if (string.IsNullOrEmpty(selectedModelId) || !modelDefinitions.Any(model => model.id == selectedModelId))
                selectedModelId = modelDefinitions[0].id;
        }
    }
}
