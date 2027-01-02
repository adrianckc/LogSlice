# LogSlice：大型 log 閱讀及可驗證證據收據

**[最新正式 Windows x64 免安裝 ZIP 及 SHA-256](https://github.com/adrianckc/LogSlice/releases/latest)** · [上一版 v1.0.0 Stable](https://github.com/adrianckc/LogSlice/releases/tag/v1.0.0) · [English](README.md)

[30 秒英文示範影片](docs/promotion-demo-v100.mp4)｜正式 v1.0.0 原生畫面、合成測試資料、無聲英文字幕。

Windows 桌面程式及 Rust CLI。無需帳戶、背景服務或外部 API；EXE 未簽署，請核對 release checksum 並遵守公司 endpoint 安全政策。

在一個 Windows 測試環境，正式 v1.0.0 CLI 於 128 MiB 合成 log 的七次隨機排列 warm-style 測試全部找出三個已知命中，中位時間 41.6 ms，CLI 子進程 peak working set 最高 4.8 MiB。只代表這個測試情境，並非全面速度或硬碟讀寫保證。[重現步驟及 Windows 工具比較](docs/BENCHMARK-COMPARISON.md)。

重點唔係再整一個 SIEM，而係**喺本機大型 log 搵到幾行、有原始 byte 位置同整份原檔 SHA-256，可以畀持有同一份原檔嘅人獨立覆核**。預設 JSON 收據無原文、檔名、路徑、搜尋字眼；唔會自動上載、記錄歷史或建立磁碟索引。

1. 解壓 Windows x64 ZIP，兩個 EXE 放喺同一位置。開 **LogSliceDesk.exe**，揀 `examples/demo.log`，搜尋 `WARN`。支援純文字／受限 regex、大細楷選項、即時結果同掃描進度。
2. 雙擊或者選擇結果，輸入行號範圍（例如 `2-4,8`），按 **Preview & hash**。程式重新讀晒原檔並計 SHA-256，展示所選完整文字；控制字元及換行以可見方式顯示。
3. 按 **Save receipt…**。預設唔包含原文；特意剔選 **Include exact bytes/text** 先包含原始 bytes 同文字。舊檔唔會覆蓋。按 **Verify receipt…** 用同一份原檔或相同副本驗證 v1/v2 收據。
4. **取消** 可停止讀取；完成前搜尋結果唔當作完整結果。右上角可切換繁體中文／English、深色／淺色（只限本程式，系統高對比優先）。Ctrl+O 選檔、Ctrl+F 搜尋框、F3 / Shift+F3 翻頁、Ctrl+R 預覽、Ctrl+S 儲存、Ctrl+Shift+V 驗證、Esc 取消。切換語言會清除暫存搜尋結果及預覽，保留已選來源同搜尋字眼。

**版本範圍：** UTF-8（可有 BOM）以及有 BOM 嘅 UTF-16LE/BE。每行原始資料最多 1 MiB；一次最多 16 個不重疊範圍、128 行、256 KiB。搜尋最多每頁 200 個命中（Windows 介面 50），包括附近行。最多六頁曾經查閱嘅結果暫存在記憶體，重用前核對本機檔案身分、大小、修改時間及變更時間；Windows 包括 CreationTime、ChangeTime 同屬性。就算同大小修改後還原普通修改時間，實測快取仍會失效。此檢查唔係整份檔案嘅雜湊證明；預設新頁會重新掃描；另有下文可選記憶體索引，不提供磁碟索引或任意行即時跳轉。跨來源事件關聯、Incident timeline 由 SentinelTrace 負責。

**安全界線：** 原檔內容唔會被改寫。請用有授權、穩定、可信目錄內嘅本機檔案。Windows 拒絕 UNC／mapped remote drive、ADS、裝置及 reparse/junction/symlink；如果檔案系統畀唔到可靠 ChangeTime，請用可信本機 NTFS 副本；檔案仍被 writer 使用時可能無法讀取。Linux 亦拒絕 symbolic link，但無承諾識別所有遠端 mount。呢個工具唔係防止惡意目錄競爭嘅安全沙箱。匯出採用不覆蓋嘅完整檔案發佈；強制中斷可能留下本工具自己嘅 staging temp 檔，需確認身份後手動移除。

收據驗證證明原檔及選擇範圍 byte 一致，**唔代表證物來源、時間、作者或法律上證物鏈**。雙方都可改原檔及收據時可製造新匹配組合。即使無原文，雜湊同長度仍可能透露資料；程式唔會自動遮敏感資訊。

[CLI 指令](README.md#cli) · [Stable 範圍、RC 實測及限制](docs/VALIDATION.md) · [研究及定位](docs/RESEARCH.md) · [後續計劃](docs/ROADMAP.md)

**v1.1.0 範圍：** Fast pages (experimental) 預設不勾選；明確啟用才使用有界記憶體分頁索引及經來源識別核對的六頁快取。完整收據 SHA-256 驗證不變，無磁碟索引或上載。改善深色介面停用 checkbox 文字對比；啟用、淺色及系統高對比沿用原生繪圖。請閱[歷史獨立候選量度](docs/GUI-SESSION-ITERATION2.md)及[版本範圍](docs/RELEASE.md)。正式套件以 GitHub Release 為準，CI artifact 本身並非正式發佈。

MIT OR Apache-2.0。

![繁體中文深色介面，模擬 150% 佈局，實際測試環境 96 DPI](docs/demo-dark-zh-HK.png)

畫面係實際 WinForms 非啟動式離屏渲染；150% 為佈局模擬，唔代表已用實體 150% 螢幕或讀屏軟件驗收。

## 歡迎試用及提供意見

先試內置合成例子。歡迎[提交 GitHub Issue](https://github.com/adrianckc/LogSlice/issues/new)，列出 OS／程式版本、預期及實際結果、收據驗證是否成功；如有幫助，可記錄該次操作時間。只提交合成或已清理的測試資料，切勿提供真實 log、完整收據、私人路徑或憑證。目前未完成獨立用戶試用。
