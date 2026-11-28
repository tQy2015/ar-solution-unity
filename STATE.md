# STATE — ar-solution-unity

最終更新: 2026-11-28（下記に日付のある項目を除き、内容は 10/11 時点。10/22 以降の進捗は一部のみ反映）

## 現在地

- 11/19（木）: 大型実証試験は成功で完了。
- 11/28: git を整理し、キャリブレーション資料（[手順書](docs/CALIBRATION_GUIDE.md)・[調査書](docs/AR_ALIGNMENT_INVESTIGATION.md)）を `docs/` に追加・更新した。資料の記述は 10/11 時点のコードが前提で、その後の Spawner 変更に対しては未再検証。STATE.md は最小化し、旧内容を [HISTORY.md](HISTORY.md) へ移した（詳細は 11/28 のコミットメッセージ）。
- 物体検出とAR表示は動作する（ユーザー報告）。次の課題は正確な位置合わせ。
- 3cmは規定面へ合わせる暫定オフセット。測定された認識誤差・最終校正値とは扱わない。

## 次の一手

- [座標系・キャリブレーション手順書](docs/CALIBRATION_GUIDE.md) の手順で、基準面・原点・軸・単位を記録する。原因の仮説と実験計画は [調査書](docs/AR_ALIGNMENT_INVESTIGATION.md)。

過去の記録・詳細は [HISTORY.md](HISTORY.md)。
