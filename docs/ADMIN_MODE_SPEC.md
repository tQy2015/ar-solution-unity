# 管理者モード仕様（AdminViewerController）

**対象**: iPadビューアーアプリ上で、展示中に複数モデルの切替・位置/角度/拡縮の微調整を行う機能。
**実装**: `Assets/Scripts/AR/AdminViewerController.cs`（UI・操作）、
`Assets/Scripts/AR/ObjectDetectionSpawner.cs`（モデル定義・調整値の保持）。
**設定用Editorツール**: `Assets/Editor/GumAdminSceneSetup.cs`（初期モデル登録）、
`Assets/Editor/SceneVersionDuplicator.cs`（シーン複製）、
`Assets/Editor/UiAdminSceneBuildSetup.cs`（iOSビルド）。

## 設計方針（2026-10-29 設計レビュー結論）

iPad実機で動くビューアーはUnityの`.unity`シーン資産をその場で作成できない
（AssetDatabaseはEditor専用APIのため）。そのため:

- **シーン複製はUnity Editorの管理者メニュー側で行う**（`SceneVersionDuplicator`）。
  実機上では行わない。
- **ビューアー内（実機含む）での調整は「設定版」としてJSON保存する**（モデル選択＋補正値）。
  `.unity`アセットは書き換えない。

## 画面構成・操作

1. 画面右上の「管理者モード」ボタンで管理パネルを開く。
   **PINゲートは現在省略**（将来、隠しコマンド経由の入室に置き換える前提の暫定措置。
   `AdminViewerController.IsCorrectPin()`に判定ロジックを残置、現UIからは未使用）。
2. **対象モデル**: ドロップダウンで切替。モデル数が増えてもレイアウトは変化しない
   （個別ボタン方式は廃止）。
3. **位置**（mm/cm単位）・**角度**（0.1°/1°単位）: X/Y/Z軸ごとに1行、
   行の左半分が位置、右半分が角度。軸ごとに背景色分け（X=赤 / Y=緑 / Z=青）。
   「−」群と「＋」群の境目、および位置ブロックと角度ブロックの間は、
   他の隣接ボタン間隔より広くとってある（誤操作防止の視認性確保）。
4. **拡縮**: 0.1%/1%単位、全軸均一倍率。
5. **現在値をこのモデルの初期値にする**: そのモデルの「初期値」（Reset基準）を
   現在の調整値に更新する。**実行中インスタンスの変更であり、`.unity`への保存はされない**
   （アプリ再起動・Play Mode終了で元の初期値に戻る）。
6. **選択モデルを初期位置へ**: 位置・角度・拡縮をすべて初期値にリセット。
7. **設定版を保存**: 選択モデルIDと全モデル分の調整値（位置・拡縮・角度）をJSONとして
   `Application.persistentDataPath/AdminViewerVersions/<名前>.json`に書き出す。
   同名は上書きしない（例外送出）。

## 設定版の読み込み（Unity Editor専用・ランタイムUIなし）

ランタイム（実機・Play Mode）側に読み込みボタンは置かない方針に変更（2026-10-29）。
代わりに`ObjectDetectionSpawner`コンポーネントのインスペクター右上の歯車メニューから
**「Load Saved Admin Version (JSON)...」**（`[ContextMenu]`）を実行し、
`AdminViewerVersions`フォルダ内のJSONファイルを選択して読み込む。

- 実装: `ObjectDetectionSpawner.LoadSavedAdminVersionFromEditor()`（`#if UNITY_EDITOR`で
  ガード・iOSビルドには含まれない）。`AdminConfigurationStore.Load()`でJSONを
  `SavedConfiguration`にデシリアライズし、既存の`ApplyModelAdjustments()`をそのまま呼ぶ。
- Play Mode中に実行すると検出済みアンカーへ即座に反映される。Edit Mode（非Play）中に
  実行しても値は保持されるが、実行中インスタンスの非シリアライズ辞書に入るだけなので
  スクリプト再コンパイル（ドメインリロード）で消える——恒久反映には別途「現在値を
  初期値にする」等での書き戻しが必要（下記の制約参照）。

## モデルの登録方法

`ObjectDetectionSpawner`コンポーネントの`Model Definitions`配列が実体。

- 恒久的に増やす場合: `Assets/Editor/GumAdminSceneSetup.cs`の配列リテラルに追記し、
  メニュー `AR Solution > Setup Administrator Viewer for Current Scene` を実行
  （シーンへの反映・保存まで行う）。
- その場限りで試す場合: Inspectorで`Model Definitions`配列に直接Prefabをドラッグ。

初期登録: Target Cube / Bear / Dummy Sphere / Dummy Capsule / Dummy Cylinder
（Dummy3種は`Assets/Models/Dummy/`、レイアウト検証用のプレースホルダー）。

## 既知の制約・未実装

- PINは暫定的に無効化中（隠しコマンド化は未着手）。
- 「設定版」の読み込みはEditorインスペクターの`[ContextMenu]`経由のみ（ランタイムUIには実装しない方針）。
- 「現在値を初期値にする」はセッション内のみ有効。恒久化するには、Editor上のPlay Mode中に
  調整→Editorスクリプトで`.unity`へ書き戻す別ツールが必要（未実装）。

## 検証用シーン・ビルド

- シーン: `Assets/Scene/Test1029_UI.unity`（`Test1022_gum.unity`から複製・動作保証版として
  `Test1022_gum.unity`自体は未変更のまま保持）
- ビルド: メニュー `AR Solution > Build Test1029_UI Scene for iOS (overwrite 1029)` →
  `Builds/iOS/1029/`（ローカルのみ・git管理外）
