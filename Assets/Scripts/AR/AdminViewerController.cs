using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace ARSolution
{
    /// <summary>
    /// 展示ビューアーの管理操作。モデル切替とマーカー基準の位置補正を行える。
    /// PINゲートは将来「隠しコマンド」経由の入室に置き換える前提で一時的に無効化してある
    /// （<see cref="IsCorrectPin"/>はそのための下地として残置・現在は未使用）。
    /// iOS PlayerではUnity scene assetを作れないため、「設定版」は選択モデルと補正値をJSONとして複製保存する。
    /// </summary>
    public class AdminViewerController : MonoBehaviour
    {
        private const float Millimetre = 0.001f;
        private const float Centimetre = 0.01f;
        private const float FineDegree = 0.1f;
        private const float CoarseDegree = 1f;
        private const float FineScale = 0.001f; // 0.1%
        private const float CoarseScale = 0.01f; // 1%

        private static readonly Color XAxisColor = new Color(0.55f, 0.16f, 0.16f, 0.55f);
        private static readonly Color YAxisColor = new Color(0.16f, 0.45f, 0.18f, 0.55f);
        private static readonly Color ZAxisColor = new Color(0.14f, 0.28f, 0.60f, 0.55f);

        [SerializeField] private ObjectDetectionSpawner spawner;
        [SerializeField, Tooltip("隠しコマンド移行後に使う想定。現在のUIからは参照されない。")]
        private string administratorPin = "1234";

        private GameObject _panel;
        private GameObject _topPanel;
        private Dropdown _modelDropdown;
        private Button _previewButton;
        private Image _previewButtonImage;
        private InputField _versionNameInput;
        private Text _status;
        private Text _offset;
        private bool _adjustMarker; // false=表示モデルを調整（既定）、true=ARターゲット（マーカー）を調整

        private void Awake()
        {
            if (spawner == null) spawner = FindObjectOfType<ObjectDetectionSpawner>();
            if (spawner == null)
            {
                Debug.LogError("[AdminViewer] ObjectDetectionSpawner が見つかりません。");
                enabled = false;
                return;
            }
            CreateUi();
        }

        private void Update()
        {
            if (_panel != null && _panel.activeSelf) UpdateOffsetLabel();
        }

        /// <summary>将来の隠しコマンド判定用。現在のUIからは呼ばれない。</summary>
        public bool IsCorrectPin(string candidate) => candidate == administratorPin;

        private void CreateUi()
        {
            var canvasObject = new GameObject("Administrator Viewer UI", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            DontDestroyOnLoad(canvasObject);
            var canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 100;
            canvasObject.GetComponent<CanvasScaler>().uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            canvasObject.GetComponent<CanvasScaler>().referenceResolution = new Vector2(1920, 1080);

            var openButton = CreateButton(canvasObject.transform, "管理者モード", new Vector2(-180, -2100), new Vector2(320, 100));
            openButton.GetComponent<RectTransform>().anchorMin = openButton.GetComponent<RectTransform>().anchorMax = new Vector2(1, 1);
            openButton.onClick.AddListener(Open);

            CreateBuildInfoLabel(canvasObject.transform);

            _topPanel = CreateTopStatusPanel(canvasObject.transform);
            _panel = CreatePanel(canvasObject.transform);
            CreatePanelContents(_panel.transform);
            RefreshTargetDropdown(); // 初期状態（表示モデル一覧）を投入
            UpdatePreviewButtonState();
            _topPanel.SetActive(false);
            _panel.SetActive(false);
        }

        /// <summary>画面左下にバージョン/ビルド日時を常時表示する。`Assets/Resources/BuildInfo.txt`は
        /// `BuildVersionStamp`（Editor専用のIPreprocessBuildWithReport）がビルドのたびに書き換える。</summary>
        private static void CreateBuildInfoLabel(Transform parent)
        {
            var buildInfoAsset = Resources.Load<TextAsset>("BuildInfo");
            var label = CreateText(parent, "BuildInfo", new Vector2(16, 16), new Vector2(800, 160), 72);
            label.text = buildInfoAsset != null ? buildInfoAsset.text : "dev-build";
            label.alignment = TextAnchor.LowerLeft;
            // legacy UI Textにウェイト指定はないため、不透明度50%で「軽さ」を表現する。
            label.color = new Color(1f, 1f, 1f, 0.5f);
            label.raycastTarget = false; // 装飾テキスト。大きな当たり判定でボタンのクリックをブロックしないように
            var rect = label.GetComponent<RectTransform>();
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 0);
        }

        /// <summary>画面上部の帯パネル。ステータス/オフセット表示はここに収容し、
        /// 画面中央〜下部はモデルが見える状態を保つ（中央に不透明プレートを置かない）。</summary>
        private GameObject CreateTopStatusPanel(Transform parent)
        {
            var panel = new GameObject("Administrator Top Panel", typeof(Image));
            panel.transform.SetParent(parent, false);
            var rect = panel.GetComponent<RectTransform>();
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 1f);
            rect.anchoredPosition = new Vector2(0, -20);
            rect.sizeDelta = new Vector2(1600, 190);
            panel.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.7f);

            _status = CreateText(panel.transform, "Status", new Vector2(0, 55), new Vector2(1540, 50), 26);
            _status.alignment = TextAnchor.MiddleCenter;

            _offset = CreateText(panel.transform, "Offset", new Vector2(0, -25), new Vector2(1540, 100), 24);
            _offset.alignment = TextAnchor.MiddleCenter;

            return panel;
        }

        private void Open()
        {
            // PIN省略中: いずれ隠しコマンドに置き換えるまでの暫定措置。
            _topPanel.SetActive(true);
            _panel.SetActive(true);
            _status.text = "管理者モード: モデルと位置を調整できます";
            spawner.SetAxisGuidesVisible(true);
            if (_adjustMarker) RefreshTargetDropdown(); // マーカー一覧は開くたびに最新化（検知が増えている可能性）
            UpdatePreviewButtonState();
            UpdateOffsetLabel();
        }

        /// <summary>対象を「ARターゲット（マーカー）」「表示モデル」のどちらで調整するか切り替える。</summary>
        private void SetAdjustTarget(bool marker)
        {
            _adjustMarker = marker;
            spawner.SetAxisGuideFrame(marker);
            if (marker && spawner.IsPreviewActive) spawner.HidePreview(); // マーカー調整中は仮表示は無関係なので解除
            RefreshTargetDropdown();
            UpdatePreviewButtonState();
        }

        /// <summary>
        /// 「モデル仮表示」ボタン。対象=表示モデルのときだけ押せる（選択不可/選択可/選択中の3状態）。
        /// 押した瞬間のARカメラ前方にモデルを仮配置し、実物のマーカーが見つからなくても調整を試せるようにする。
        /// </summary>
        private void TogglePreview()
        {
            if (spawner.IsPreviewActive)
            {
                spawner.HidePreview();
            }
            else if (!spawner.ShowPreview())
            {
                _status.text = "仮表示に失敗しました（ARカメラが見つかりません）";
            }
            UpdatePreviewButtonState();
            UpdateOffsetLabel();
        }

        private void UpdatePreviewButtonState()
        {
            _previewButton.interactable = !_adjustMarker; // 選択不可: マーカー調整中
            var label = _previewButton.GetComponentInChildren<Text>();
            if (!_previewButton.interactable)
            {
                label.text = "モデル仮表示";
                _previewButtonImage.color = ButtonColor;
            }
            else if (spawner.IsPreviewActive)
            {
                label.text = "仮表示中（解除）"; // 選択中
                _previewButtonImage.color = new Color(0.2f, 0.7f, 0.3f, 1f);
            }
            else
            {
                label.text = "モデル仮表示"; // 選択可
                _previewButtonImage.color = ButtonColor;
            }
        }

        private void RefreshTargetDropdown()
        {
            _modelDropdown.ClearOptions();
            var options = _adjustMarker
                ? (spawner.DetectedMarkerNames.Count > 0 ? spawner.DetectedMarkerNames.ToList() : new List<string> { "(未検知)" })
                : spawner.ModelDefinitions.Select(m => string.IsNullOrEmpty(m.label) ? m.id : m.label).ToList();
            _modelDropdown.AddOptions(options);
            _modelDropdown.value = 0;
            _modelDropdown.RefreshShownValue();
            SelectDropdownIndex(0);
        }

        private void SelectDropdownIndex(int index)
        {
            if (_adjustMarker)
            {
                if (index >= spawner.DetectedMarkerNames.Count) return; // "(未検知)"のプレースホルダ
                var name = spawner.DetectedMarkerNames[index];
                _status.text = spawner.SelectMarker(name) ? $"マーカーを {name} に切り替えました" : "マーカーの切替に失敗しました";
                UpdateOffsetLabel();
            }
            else
            {
                SelectModel(spawner.ModelDefinitions[index].id);
            }
        }

        private void Close()
        {
            _topPanel.SetActive(false);
            _panel.SetActive(false);
            spawner.SetAxisGuidesVisible(false);
        }

        private void SelectModel(string id)
        {
            _status.text = spawner.SelectModel(id) ? $"モデルを {id} に切り替えました" : "モデルの切替に失敗しました";
            UpdateOffsetLabel();
        }

        private void Nudge(Vector3 amount)
        {
            if (_adjustMarker) spawner.NudgeMarkerOffset(amount);
            else spawner.NudgeLocalOffset(amount);
            UpdateOffsetLabel();
        }

        private void NudgeRotation(Vector3 degrees)
        {
            if (_adjustMarker) spawner.NudgeMarkerRotation(degrees);
            else spawner.NudgeLocalRotation(degrees);
            UpdateOffsetLabel();
        }

        private void NudgeScale(float percentDelta)
        {
            spawner.NudgeUniformScale(percentDelta);
            UpdateOffsetLabel();
        }

        private void SaveVersion()
        {
            var name = _versionNameInput.text.Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                _status.text = "設定版の名前を入力してください";
                return;
            }

            try
            {
                var path = AdminConfigurationStore.Save(name, spawner.SelectedModelId, spawner.CaptureModelAdjustments());
                _status.text = $"保存しました: {path}";
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                _status.text = "保存に失敗しました";
            }
        }

        private void SetCurrentAsDefault()
        {
            spawner.SetCurrentAdjustmentAsDefaultForSelectedModel();
            _status.text = $"{spawner.SelectedModelId} の初期値を現在位置に更新しました（このセッション中のみ有効）";
            UpdateOffsetLabel();
        }

        private void UpdateOffsetLabel()
        {
            if (_adjustMarker)
            {
                var offset = spawner.CurrentMarkerLocalOffset;
                var rotation = spawner.CurrentMarkerLocalEulerRotation;
                _offset.text = $"ARターゲット: {spawner.SelectedMarkerName ?? "(未検知)"}\n" +
                               $"位置 [mm]  X {offset.x * 1000f:F1} / Y {offset.y * 1000f:F1} / Z {offset.z * 1000f:F1}\n" +
                               $"角度 [°]  X {rotation.x:F1} / Y {rotation.y:F1} / Z {rotation.z:F1}";
            }
            else
            {
                var offset = spawner.CurrentLocalOffset;
                var rotation = spawner.CurrentLocalEulerRotation;
                var scalePercent = spawner.CurrentScaleMultiplier * 100f;
                _offset.text = $"表示モデル: {spawner.SelectedModelId}\n" +
                               $"位置 [mm]  X {offset.x * 1000f:F1} / Y {offset.y * 1000f:F1} / Z {offset.z * 1000f:F1}\n" +
                               $"角度 [°]  X {rotation.x:F1} / Y {rotation.y:F1} / Z {rotation.z:F1}　　拡大・縮小 {scalePercent:F1}%";
            }
        }

        // パネルを画面下へ移動・黒いプレートを縦25%縮小したため、内部レイアウトも全体に0.75倍している。
        private const float V = 0.75f;
        // 色帯をボタン群の外周より一回り大きくし、上下左右へはみ出させて視認性を高める量
        private const float StripOverflowX = 40f;
        private const float StripOverflowY = 16f;
        // 位置/角度ブロック間の隙間を旧来の150から半分(75)へ詰めるためのブロック中心シフト量
        private const float BlockShift = 37.5f;
        private const float LeftBlockX = -390f + BlockShift;
        private const float RightBlockX = 390f - BlockShift;

        private void CreatePanelContents(Transform parent)
        {
            var targetLabel = CreateText(parent, "TargetLabel", new Vector2(-745, 370 * V), new Vector2(70, 70 * V), 30);
            targetLabel.alignment = TextAnchor.MiddleRight;
            targetLabel.text = "対象";

            var targetToggleGroup = new GameObject("TargetToggleGroup").AddComponent<ToggleGroup>();
            targetToggleGroup.transform.SetParent(parent, false);
            targetToggleGroup.allowSwitchOff = false;

            var markerToggle = CreateRadioToggle(parent, "ARターゲット", new Vector2(-560, 370 * V), new Vector2(230, 65 * V), targetToggleGroup);
            var modelToggle = CreateRadioToggle(parent, "表示モデル", new Vector2(-310, 370 * V), new Vector2(230, 65 * V), targetToggleGroup);
            modelToggle.isOn = true; // 既定は表示モデルを調整
            markerToggle.onValueChanged.AddListener(isOn => { if (isOn) SetAdjustTarget(true); });
            modelToggle.onValueChanged.AddListener(isOn => { if (isOn) SetAdjustTarget(false); });

            _modelDropdown = CreateTargetDropdown(parent, new Vector2(100, 370 * V), new Vector2(500, 70 * V));

            _previewButton = CreateButton(parent, "モデル仮表示", new Vector2(480, 370 * V), new Vector2(220, 65 * V));
            _previewButtonImage = _previewButton.GetComponent<Image>();
            _previewButton.onClick.AddListener(TogglePreview);

            // 「拡縮」ラベル(fontSize 30)に合わせて大きめに揃える
            CreateText(parent, "ColumnHeaderPos", new Vector2(LeftBlockX, 270 * V), new Vector2(600, 40 * V), 30).text = "位置";
            CreateText(parent, "ColumnHeaderRot", new Vector2(RightBlockX, 270 * V), new Vector2(600, 40 * V), 30).text = "角度";

            // ミスタッチ防止のため行間隔(RowPitch)は旧来の60(=80*V)より50%広い90に設定。
            const float RowPitch = 90f;
            var rowY = 225f - RowPitch; // ColumnHeader(225)の次の行から開始
            CreateAxisControls(parent, "X", Vector3.right, XAxisColor, rowY);
            rowY -= RowPitch;
            CreateAxisControls(parent, "Y", Vector3.up, YAxisColor, rowY);
            rowY -= RowPitch;
            CreateAxisControls(parent, "Z", Vector3.forward, ZAxisColor, rowY);
            rowY -= RowPitch;
            CreateScaleControls(parent, rowY);
            rowY -= RowPitch;

            // 「保存」「初期化」もX/Y/Z/拡縮と同じグリッド行として追加（左ブロック=入力/主操作、右ブロック=関連ボタン）
            var saveLabel = CreateText(parent, "SaveLabel", new Vector2(-745, rowY), new Vector2(70, 70 * V), 30);
            saveLabel.alignment = TextAnchor.MiddleRight;
            saveLabel.text = "保存";
            _versionNameInput = CreateInput(parent, "設定版名", new Vector2(LeftBlockX - 15, rowY), new Vector2(600, 65 * V), "設定版名");
            _versionNameInput.text = "offsetValue";
            var save = CreateButton(parent, "設定版を保存", new Vector2(130, rowY), new Vector2(300, 65 * V));
            save.onClick.AddListener(SaveVersion);
            rowY -= RowPitch;

            var initLabel = CreateText(parent, "InitLabel", new Vector2(-745, rowY), new Vector2(70, 70 * V), 30);
            initLabel.alignment = TextAnchor.MiddleRight;
            initLabel.text = "初期化";
            var setDefault = CreateButton(parent, "現在値をこのモデルの初期値にする", new Vector2(LeftBlockX - 15, rowY), new Vector2(600, 65 * V));
            setDefault.onClick.AddListener(SetCurrentAsDefault);
            var reset = CreateButton(parent, "選択対象を初期位置へ", new Vector2(282.5f, rowY), new Vector2(290, 65 * V));
            reset.onClick.AddListener(() =>
            {
                if (_adjustMarker)
                {
                    spawner.ResetCurrentMarkerOffset();
                    spawner.ResetCurrentMarkerRotation();
                }
                else
                {
                    spawner.ResetCurrentModelOffset();
                    spawner.ResetCurrentModelRotation();
                    spawner.ResetCurrentModelScale();
                }
                UpdateOffsetLabel();
            });
            var close = CreateButton(parent, "閉じる", new Vector2(557.5f, rowY), new Vector2(220, 65 * V));
            close.onClick.AddListener(Close);
        }

        private Dropdown CreateTargetDropdown(Transform parent, Vector2 position, Vector2 size)
        {
            var dropdownObject = new GameObject("ModelDropdown", typeof(Image), typeof(Dropdown));
            dropdownObject.transform.SetParent(parent, false);
            var rect = dropdownObject.GetComponent<RectTransform>();
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
            dropdownObject.GetComponent<Image>().color = Color.white;
            var dropdown = dropdownObject.GetComponent<Dropdown>();

            var label = CreateText(dropdownObject.transform, "Label", Vector2.zero, size - new Vector2(60, 10), 28);
            label.color = Color.black;
            label.alignment = TextAnchor.MiddleLeft;
            dropdown.captionText = label;

            var template = new GameObject("Template", typeof(Image), typeof(ScrollRect));
            template.transform.SetParent(dropdownObject.transform, false);
            var templateRect = template.GetComponent<RectTransform>();
            templateRect.pivot = new Vector2(0.5f, 1f);
            templateRect.anchorMin = new Vector2(0, 0);
            templateRect.anchorMax = new Vector2(1, 0);
            templateRect.anchoredPosition = new Vector2(0, 2);
            templateRect.sizeDelta = new Vector2(0, 320);
            template.GetComponent<Image>().color = Color.white;

            var viewport = new GameObject("Viewport", typeof(Image), typeof(Mask));
            viewport.transform.SetParent(template.transform, false);
            viewport.GetComponent<Image>().color = Color.white;
            viewport.GetComponent<Mask>().showMaskGraphic = false;
            var viewportRect = viewport.GetComponent<RectTransform>();
            viewportRect.anchorMin = Vector2.zero;
            viewportRect.anchorMax = Vector2.one;
            viewportRect.sizeDelta = Vector2.zero;
            viewportRect.pivot = new Vector2(0, 1);

            var content = new GameObject("Content", typeof(RectTransform));
            content.transform.SetParent(viewport.transform, false);
            var contentRect = content.GetComponent<RectTransform>();
            contentRect.anchorMin = new Vector2(0, 1);
            contentRect.anchorMax = new Vector2(1, 1);
            contentRect.pivot = new Vector2(0.5f, 1f);
            contentRect.anchoredPosition = Vector2.zero;
            contentRect.sizeDelta = new Vector2(0, 60);

            var item = new GameObject("Item", typeof(Toggle));
            item.transform.SetParent(content.transform, false);
            var itemRect = item.GetComponent<RectTransform>();
            itemRect.anchorMin = new Vector2(0, 0.5f);
            itemRect.anchorMax = new Vector2(1, 0.5f);
            itemRect.sizeDelta = new Vector2(0, 60);

            var itemBackground = new GameObject("Item Background", typeof(Image));
            itemBackground.transform.SetParent(item.transform, false);
            var itemBgRect = itemBackground.GetComponent<RectTransform>();
            itemBgRect.anchorMin = Vector2.zero;
            itemBgRect.anchorMax = Vector2.one;
            itemBgRect.sizeDelta = Vector2.zero;
            itemBackground.GetComponent<Image>().color = new Color(0.9f, 0.9f, 0.9f, 1f);

            var itemCheckmark = new GameObject("Item Checkmark", typeof(Image));
            itemCheckmark.transform.SetParent(item.transform, false);
            var checkRect = itemCheckmark.GetComponent<RectTransform>();
            checkRect.anchorMin = new Vector2(0, 0.5f);
            checkRect.anchorMax = new Vector2(0, 0.5f);
            checkRect.sizeDelta = new Vector2(30, 30);
            checkRect.anchoredPosition = new Vector2(20, 0);
            itemCheckmark.GetComponent<Image>().color = new Color(0.2f, 0.6f, 0.9f, 1f);

            var itemLabel = CreateText(item.transform, "Item Label", Vector2.zero, new Vector2(0, 60), 26);
            var itemLabelRect = itemLabel.GetComponent<RectTransform>();
            itemLabelRect.anchorMin = Vector2.zero;
            itemLabelRect.anchorMax = Vector2.one;
            itemLabelRect.offsetMin = new Vector2(40, 2);
            itemLabelRect.offsetMax = new Vector2(-10, -2);
            itemLabel.color = Color.black;
            itemLabel.alignment = TextAnchor.MiddleLeft;

            var toggle = item.GetComponent<Toggle>();
            toggle.targetGraphic = itemBackground.GetComponent<Image>();
            toggle.graphic = itemCheckmark.GetComponent<Image>();
            toggle.isOn = true;

            var scrollRect = template.GetComponent<ScrollRect>();
            scrollRect.content = contentRect;
            scrollRect.viewport = viewportRect;
            scrollRect.horizontal = false;
            scrollRect.vertical = true;
            scrollRect.movementType = ScrollRect.MovementType.Clamped;

            dropdown.itemText = itemLabel;
            dropdown.template = templateRect;
            template.SetActive(false);

            dropdown.onValueChanged.AddListener(SelectDropdownIndex);

            return dropdown;
        }

        private static Sprite _circleSprite;

        /// <summary>丸スプライトをコードで生成する（Unity標準リソースに円が無いため）。初回のみ生成しキャッシュ。</summary>
        private static Sprite GetCircleSprite()
        {
            if (_circleSprite != null) return _circleSprite;
            const int size = 64;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var center = new Vector2(size / 2f, size / 2f);
            var radius = size / 2f - 1f;
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    var inside = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), center) <= radius;
                    texture.SetPixel(x, y, inside ? Color.white : new Color(1f, 1f, 1f, 0f));
                }
            }
            texture.Apply();
            _circleSprite = Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
            return _circleSprite;
        }

        /// <summary>丸い枠＋中心ドットの古典的なラジオボタン見た目。排他性はToggleGroupで担保する。</summary>
        private static Toggle CreateRadioToggle(Transform parent, string label, Vector2 position, Vector2 size, ToggleGroup group)
        {
            var go = new GameObject(label, typeof(Image), typeof(Toggle));
            go.transform.SetParent(parent, false);
            var bgImage = go.GetComponent<Image>();
            bgImage.color = new Color(0f, 0f, 0f, 0.001f); // ほぼ透明。行全体をクリック領域にするためだけに存在
            var rect = go.GetComponent<RectTransform>();
            rect.anchoredPosition = position;
            rect.sizeDelta = size;

            const float circleSize = 40f;
            const float padding = 10f;

            var ring = new GameObject("Ring", typeof(Image));
            ring.transform.SetParent(go.transform, false);
            var ringImage = ring.GetComponent<Image>();
            ringImage.sprite = GetCircleSprite();
            ringImage.color = Color.white;
            var ringRect = ring.GetComponent<RectTransform>();
            ringRect.anchorMin = ringRect.anchorMax = new Vector2(0f, 0.5f);
            ringRect.pivot = new Vector2(0f, 0.5f);
            ringRect.anchoredPosition = new Vector2(0f, 0f);
            ringRect.sizeDelta = new Vector2(circleSize, circleSize);

            var dot = new GameObject("Dot", typeof(Image));
            dot.transform.SetParent(ring.transform, false);
            var dotImage = dot.GetComponent<Image>();
            dotImage.sprite = GetCircleSprite();
            dotImage.color = new Color(0.16f, 0.55f, 0.9f, 1f);
            var dotRect = dot.GetComponent<RectTransform>();
            dotRect.anchorMin = Vector2.zero;
            dotRect.anchorMax = Vector2.one;
            var inset = circleSize * 0.26f;
            dotRect.offsetMin = new Vector2(inset, inset);
            dotRect.offsetMax = new Vector2(-inset, -inset);

            var textGO = new GameObject("Label", typeof(Text));
            textGO.transform.SetParent(go.transform, false);
            var textRect = textGO.GetComponent<RectTransform>();
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = new Vector2(circleSize + padding * 2, 0f);
            textRect.offsetMax = Vector2.zero;
            var text = textGO.GetComponent<Text>();
            text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.fontSize = 24;
            text.color = Color.white;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.text = label;
            text.alignment = TextAnchor.MiddleLeft;

            var toggle = go.GetComponent<Toggle>();
            toggle.targetGraphic = bgImage;
            toggle.graphic = dotImage;
            toggle.group = group;
            return toggle;
        }

        /// <summary>
        /// 1行を左右半分に分割し、左半分に位置（mm/cm）、右半分に角度（0.1°/1°）の調整ボタンを並べる。
        /// </summary>
        private void CreateAxisControls(Transform parent, string axisName, Vector3 axis, Color rowColor, float y)
        {
            // 色帯は位置ブロック用・角度ブロック用で分け、間に縦の隙間を作る（1本の帯で繋げない）
            // ボタン群の外周より一回り大きくし、色帯が上下左右にはみ出して見えるようにする(視認性強化)
            CreateRowStrip(parent, $"AxisRow_{axisName}_Pos", new Vector2(LeftBlockX, y), new Vector2(630 + StripOverflowX, 80 * V + StripOverflowY), rowColor);
            CreateRowStrip(parent, $"AxisRow_{axisName}_Rot", new Vector2(RightBlockX, y), new Vector2(630 + StripOverflowX, 80 * V + StripOverflowY), rowColor);

            var label = CreateText(parent, $"AxisLabel_{axisName}", new Vector2(-745, y), new Vector2(70, 70 * V), 34);
            label.alignment = TextAnchor.MiddleRight;
            label.text = axisName;
            label.fontStyle = FontStyle.Bold;

            // 位置（左半分、単位をmmに統一）: -/+ の切り替わり目だけ他の間隔より広くあける
            CreateNudgeButton(parent, "-10mm", new Vector2(-640 + BlockShift, y), axis * -Centimetre, fine: false);
            CreateNudgeButton(parent, "-1mm", new Vector2(-485 + BlockShift, y), axis * -Millimetre, fine: true);
            CreateNudgeButton(parent, "+1mm", new Vector2(-295 + BlockShift, y), axis * Millimetre, fine: true);
            CreateNudgeButton(parent, "+10mm", new Vector2(-140 + BlockShift, y), axis * Centimetre, fine: false);
            CreateCenterLine(parent, LeftBlockX, y);

            // 角度（右半分、位置ブロックとの間隔を半分に詰める）
            CreateRotateButton(parent, "-1.0°", new Vector2(140 - BlockShift, y), axis * -CoarseDegree, fine: false);
            CreateRotateButton(parent, "-0.1°", new Vector2(295 - BlockShift, y), axis * -FineDegree, fine: true);
            CreateRotateButton(parent, "+0.1°", new Vector2(485 - BlockShift, y), axis * FineDegree, fine: true);
            CreateRotateButton(parent, "+1.0°", new Vector2(640 - BlockShift, y), axis * CoarseDegree, fine: false);
            CreateCenterLine(parent, RightBlockX, y);
        }

        private static void CreateRowStrip(Transform parent, string name, Vector2 position, Vector2 size, Color color)
        {
            var strip = new GameObject(name, typeof(Image));
            strip.transform.SetParent(parent, false);
            var rect = strip.GetComponent<RectTransform>();
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
            strip.GetComponent<Image>().color = color;
        }

        /// <summary>-/+ の切り替わり目（0の位置）を示す白い縦線。</summary>
        private static void CreateCenterLine(Transform parent, float x, float y)
        {
            var line = new GameObject("CenterLine", typeof(Image));
            line.transform.SetParent(parent, false);
            var rect = line.GetComponent<RectTransform>();
            rect.anchoredPosition = new Vector2(x, y);
            rect.sizeDelta = new Vector2(4, 70 * V + StripOverflowY);
            line.GetComponent<Image>().color = Color.white;
        }

        private void CreateNudgeButton(Transform parent, string label, Vector2 position, Vector3 amount, bool fine)
        {
            var button = CreateButton(parent, label, position, new Vector2(130, 70 * V), fine ? ButtonColorFine : ButtonColor);
            button.onClick.AddListener(() => Nudge(amount));
        }

        private void CreateRotateButton(Transform parent, string label, Vector2 position, Vector3 degrees, bool fine)
        {
            var button = CreateButton(parent, label, position, new Vector2(130, 70 * V), fine ? ButtonColorFine : ButtonColor);
            button.onClick.AddListener(() => NudgeRotation(degrees));
        }

        private static readonly Color ScaleRowColor = new Color(0.4f, 0.32f, 0.08f, 0.55f);

        /// <summary>
        /// 均一スケールの調整行。0.1%/1%単位で全軸同時に拡大縮小する。
        /// X/Y/Z行の「位置」ブロックと同じ左端・幅に揃え、右半分（角度ブロック相当）は使わない。
        /// </summary>
        private void CreateScaleControls(Transform parent, float y)
        {
            CreateRowStrip(parent, "ScaleRow", new Vector2(LeftBlockX, y), new Vector2(630 + StripOverflowX, 80 * V + StripOverflowY), ScaleRowColor);

            var label = CreateText(parent, "ScaleLabel", new Vector2(-745, y), new Vector2(70, 70 * V), 30);
            label.alignment = TextAnchor.MiddleRight;
            label.text = "拡縮"; // %以外の単位がないため単位表記は付けない（位置「mm」・角度「0.1°/1°」と異なり無し）

            CreateScaleButton(parent, "-1.0%", new Vector2(-640 + BlockShift, y), -CoarseScale, fine: false);
            CreateScaleButton(parent, "-0.1%", new Vector2(-485 + BlockShift, y), -FineScale, fine: true);
            CreateScaleButton(parent, "+0.1%", new Vector2(-295 + BlockShift, y), FineScale, fine: true);
            CreateScaleButton(parent, "+1.0%", new Vector2(-140 + BlockShift, y), CoarseScale, fine: false);
            CreateCenterLine(parent, LeftBlockX, y);
        }

        private void CreateScaleButton(Transform parent, string label, Vector2 position, float percentDelta, bool fine)
        {
            var button = CreateButton(parent, label, position, new Vector2(130, 70 * V), fine ? ButtonColorFine : ButtonColor);
            button.onClick.AddListener(() => NudgeScale(percentDelta));
        }

        private static GameObject CreatePanel(Transform parent)
        {
            var panel = new GameObject("Administrator Panel", typeof(Image));
            panel.transform.SetParent(parent, false);
            var rect = panel.GetComponent<RectTransform>();
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0f);
            // 子はパネル矩形の幾何中心(= anchoredPosition.y + 高さ/2)を基準に配置される。
            // 中心を動かすと上下の内容が「同じ量だけ」一緒に動くため、上端・下端マージンを
            // 個別に追い込むことはできない（片方を詰めればもう片方が伸びる）。
            // そのため anchoredPosition=0（パネル下端を画面下端ちょうどに固定）とし、
            // 高さは最下段（閉じるボタン列、行間拡大でrowY=-315）が画面内に収まるよう720に設定。
            rect.sizeDelta = new Vector2(1700, 800);
            rect.anchoredPosition = new Vector2(0, 0);
            panel.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.88f);
            return panel;
        }

        private static readonly Color ButtonColor = new Color(0.16f, 0.36f, 0.62f, 1f);
        // 細かい刻み(mm/0.1°/0.1%側)は粗い刻みより少し暗くして見分けやすくする
        private static readonly Color ButtonColorFine = new Color(0.16f * 0.65f, 0.36f * 0.65f, 0.62f * 0.65f, 1f);

        private static Button CreateButton(Transform parent, string label, Vector2 position, Vector2 size, Color? color = null)
        {
            var buttonObject = new GameObject(label, typeof(Image), typeof(Button));
            buttonObject.transform.SetParent(parent, false);
            var image = buttonObject.GetComponent<Image>();
            image.color = color ?? ButtonColor;
            var rect = buttonObject.GetComponent<RectTransform>();
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
            var text = CreateText(buttonObject.transform, "Label", Vector2.zero, size, 26);
            text.text = label;
            text.alignment = TextAnchor.MiddleCenter;
            return buttonObject.GetComponent<Button>();
        }

        private static Text CreateText(Transform parent, string name, Vector2 position, Vector2 size, int fontSize)
        {
            var textObject = new GameObject(name, typeof(Text));
            textObject.transform.SetParent(parent, false);
            var rect = textObject.GetComponent<RectTransform>();
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
            var text = textObject.GetComponent<Text>();
            text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.fontSize = fontSize;
            text.color = Color.white;
            // Box高さ < 行の実際の高さだとVertical Overflow=Truncateで行ごと消えるため、
            // はみ出しを許容してそのまま描画する（box幅/高さはあくまでレイアウト用の目安値として使う）。
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            return text;
        }

        private static InputField CreateInput(Transform parent, string name, Vector2 position, Vector2 size, string placeholder)
        {
            var inputObject = new GameObject(name, typeof(Image), typeof(InputField));
            inputObject.transform.SetParent(parent, false);
            inputObject.GetComponent<Image>().color = Color.white;
            var rect = inputObject.GetComponent<RectTransform>();
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
            var input = inputObject.GetComponent<InputField>();
            var text = CreateText(inputObject.transform, "Text", Vector2.zero, size - new Vector2(30, 0), 28);
            text.color = Color.black;
            text.alignment = TextAnchor.MiddleLeft;
            var hint = CreateText(inputObject.transform, "Placeholder", Vector2.zero, size - new Vector2(30, 0), 28);
            hint.text = placeholder;
            hint.color = new Color(0.3f, 0.3f, 0.3f, 1f);
            hint.alignment = TextAnchor.MiddleLeft;
            input.textComponent = text;
            input.placeholder = hint;
            return input;
        }
    }

    public static class AdminConfigurationStore
    {
        [Serializable]
        public class SavedConfiguration
        {
            public string selectedModelId;
            public ObjectDetectionSpawner.ModelAdjustment[] offsets;
        }

        public static string Save(string versionName, string selectedModelId, ObjectDetectionSpawner.ModelAdjustment[] offsets)
        {
            var safeName = string.Concat(versionName.Where(character => !Path.GetInvalidFileNameChars().Contains(character))).Trim();
            if (string.IsNullOrWhiteSpace(safeName)) throw new ArgumentException("設定版名が不正です。", nameof(versionName));
            var directory = Path.Combine(Application.persistentDataPath, "AdminViewerVersions");
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, safeName + ".json");
            if (File.Exists(path)) throw new IOException("同名の設定版が既にあります。");
            var json = JsonUtility.ToJson(new SavedConfiguration { selectedModelId = selectedModelId, offsets = offsets }, true);
            File.WriteAllText(path, json);
            return path;
        }

        /// <summary>保存済みJSONを読み込む。Unity Editorのインスペクター（ContextMenu）からの利用を想定。</summary>
        public static SavedConfiguration Load(string path)
        {
            return JsonUtility.FromJson<SavedConfiguration>(File.ReadAllText(path));
        }

        public static string VersionsDirectory =>
            Path.Combine(Application.persistentDataPath, "AdminViewerVersions");
    }
}
