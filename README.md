# <img src="images/icon.png" width="52" height="52" align="center" alt=""> Plate Studio

適用於 Windows x64、Dalamud API 15。使用本機 15.0.4.3 的組件編譯，無需 HaselTweaks、Splatoon 或其他插件。

## 安裝

1. 在 Dalamud 的自訂插件庫加入 [WayneXXDD 插件清單](https://raw.githubusercontent.com/WayneXXDD/DalamudPlugins/main/pluginmaster.json)。已訂閱的人不用再加。
2. 在插件安裝器搜尋並啟用 Plate Studio，於聊天室輸入 `/platebook`。也可以用插件的設定按鈕開啟。
3. 首次使用可先開自己的冒險者名片，測試擷取、重讀與縮圖。建議先只看預覽並取消編輯，確認構圖與選單同步後再正式儲存。

## 使用方式

**一筆收藏包含兩份可獨立匯入的資料。** 舊版已收藏的名片可繼續使用。不必開啟收藏管理視窗就能進行以下操作。

| 遊戲視窗 | 快捷按鈕 | 效果 |
| --- | --- | --- |
| 其他玩家的冒險者名片 | 擷取收藏 | 一次保存肖像和名片版面，以日期時間命名。 |
| Edit Portrait | 匯入肖像 | 套用角色構圖、背景、肖像框和裝飾，保留自己的名片版面。 |
| Edit Plate Design → Edit Plate | 匯入版面 | 套用名片的八個設計項目與肖像左右配置，保留肖像本身。 |

快捷鈕優先放在視窗右上角外側。空間不足時移到其他空位，四側都容不下時會隱藏。也可用 `/platebook` 操作、搜尋、改名、封存、取回或複製設定 JSON。只有按下擷取時才會收藏。重名仍會分開保存。

匯入前先等遊戲畫面載入，關閉下拉選單或圖鑑。從收藏中挑選後等預覽完成，期間請保持編輯頁開啟。可以從同一個匯入選單「還原上一步」，或取消遊戲編輯。滿意後自行按遊戲的 **Save**。

版面匯入會按底版、圖樣、襯底、上下邊框、肖像外框、名片外框、裝飾及左右配置逐項核對。未解鎖的素材會保留現值。若遊戲未確認更新或偵測到額外修改，會中止後續操作。先檢查預覽，必要時取消編輯。

## 能複製的範圍

肖像保存鏡頭位置、注視點、旋轉、縮放、動作、動畫時間、表情、頭部和眼睛方向、兩種燈光的亮度與 RGB、直射光角度、背景、肖像框及肖像裝飾。未解鎖或職業不適用的素材會保留原值。不同種族、身高、服裝、武器和可用動作可能令構圖有差異，遊戲本身的臉部入鏡等儲存限制仍然有效。

不複製他人的姓名、角色 ID、裝備資料、個人簡介或權限。插件不發送網路請求，不自動儲存遊戲名片。預設的「存縮圖」會在本機留下對方的肖像影像，可以取消。PNG 只有角色肖像材質，可能不含外框、裝飾與名片背景，並非整張名片截圖。縮圖不可用時仍會保存設定。

## 備份與復原

用「複製資料夾路徑」取得本機的收藏目錄。它是 Dalamud 配給此插件的設定目錄下的 `Library`。每筆收藏以同一組隨機檔名保存一份 JSON 及選用的 PNG。備份整個 Library 即可。要還原時將自己的備份依原檔名放回，按「重讀」。已損壞、欄位缺漏或格式不符的 JSON 會略過並保留原檔。勿以外來資料取代自己的收藏。

## 從原始碼編譯與離線驗證

需 .NET 10 SDK、PowerShell 7 及本機 API 15 相依組件。專案預設讀取 `%APPDATA%\XIVLauncher\addon\Hooks\15.0.4.3`，可透過參數指定。無須下載額外 NuGet 套件。

```powershell
.\Verify.ps1
# 若在其他目錄
.\Verify.ps1 -DalamudDir 'D:\Path\To\Dalamud'
```

Release 輸出在 `Plugin\bin\Release\net10.0-windows`。測試涵蓋 DLL 和 manifest、模擬服務註冊與卸載、收藏讀寫、擷取條件、編輯器選項與縮圖生命週期。模擬資料無法驗證實際遊戲的記憶體狀態、材質內容、臉部位置、各控件同步與原生儲存結果。


## 發布與更新

推送至 `main` 會啟動 GitHub Actions，也能在 Actions 裡選擇 **Build and publish** 手動重跑。發行新版時需同步提高專案的 `Version` 及插件 JSON 的 `AssemblyVersion`。若 DLL 變更但版本號未變，或嘗試降版，工作流程會停止發布。

通過編譯、離線測試及安裝包核對後，工作流程會一起更新 `plugin-repo` 分支內的安裝包、`build-manifest.json` 與 `validation-report.json`。主插件庫 [DalamudPlugins](https://github.com/WayneXXDD/DalamudPlugins) 定時同步，使用者只需訂閱原本的清單。
