# LogSlice：大型日誌可覆核證據交接工具

**v1.0.0-rc.1 Release Candidate**（未簽署、非 Stable）· [English](README.md)

重點唔係再整一個 SIEM，而係**喺本機大型 log 搵到幾行、有原始 byte 位置同整份原檔 SHA-256，可以畀持有同一份原檔嘅人獨立覆核**。預設 JSON 收據無原文、檔名、路徑、搜尋字眼；唔會自動上載、記錄歷史或建立磁碟索引。

1. 解壓 Windows x64 ZIP，兩個 EXE 放喺同一位置。開 **LogSliceDesk.exe**，揀 `examples/demo.log`，搜尋 `WARN`。支援純文字／受限 regex、大細楷選項、即時結果同掃描進度。
2. 雙擊或者選擇結果，輸入行號範圍（例如 `2-4,8`），按 **Preview & hash**。程式重新讀晒原檔並計 SHA-256，展示所選完整文字；控制字元及換行以可見方式顯示。
3. 按 **Save receipt…**。預設唔包含原文；特意剔選 **Include exact bytes/text** 先包含原始 bytes 同文字。舊檔唔會覆蓋。按 **Verify receipt…** 用同一份原檔或相同副本驗證 v1/v2 收據。
4. **Cancel** 可停止讀取；完成前搜尋結果唔當作完整結果。Ctrl+F 搜尋框，F3 / Shift+F3 翻頁。

**版本範圍：** UTF-8（可有 BOM）以及有 BOM 嘅 UTF-16LE/BE。每行原始資料最多 1 MiB；一次最多 16 個不重疊範圍、128 行、256 KiB。搜尋最多每頁 200 個命中（Windows 介面 50），包括附近行。最多六頁曾經查閱嘅結果暫存在記憶體，重用前核對本機檔案身分；新頁會重新掃描，未有稀疏行索引或任意行即時跳轉。跨來源事件關聯、Incident timeline 由 SentinelTrace 負責。

**安全界線：** 原檔內容唔會被改寫。請用有授權、穩定、可信目錄內嘅本機檔案。Windows 拒絕 UNC／mapped remote drive、ADS、裝置及 reparse/junction/symlink；檔案仍被 writer 使用時可能無法讀取。Linux 亦拒絕 symbolic link，但無承諾識別所有遠端 mount。呢個工具唔係防止惡意目錄競爭嘅安全沙箱。匯出採用不覆蓋嘅完整檔案發佈；強制中斷可能留下本工具自己嘅 staging temp 檔，需確認身份後手動移除。

收據驗證證明原檔及選擇範圍 byte 一致，**唔代表證物來源、時間、作者或法律上證物鏈**。雙方都可改原檔及收據時可製造新匹配組合。即使無原文，雜湊同長度仍可能透露資料；程式唔會自動遮敏感資訊。

[CLI 指令](README.md#cli) · [RC 實測及限制](docs/VALIDATION.md) · [研究及定位](docs/RESEARCH.md) · [後續計劃](docs/ROADMAP.md)

MIT OR Apache-2.0。
