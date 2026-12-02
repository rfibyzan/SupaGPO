# Audit: Grand Piece macro asli vs SupaGPO (2026-12-02)

Target: `%LOCALAPPDATA%\AstroGpoTrickOrTreat\Runtime\9940A598876FF4F89D3E\GpoTrickOrTreat.Native.exe`
(SHA-256 `c810aec8…e084b`, build 2026-10-30, .NET 8 NativeAOT, RTR 9.1).

## Metode

1. String literal NativeAOT disimpan terkompresi ("dehydrated"); pemindaian file biasa hanya melihat
   potongannya. Parser NativeAOT bawaan REA (`rea-agents/dist/domain/native/nativeAotPe.js`,
   `parseNativeAotPe`) dijalankan langsung dengan Node untuk merehidrasi section `hydrated`
   (11.790.008 byte di VA `0x141399000`): 11.691 string literal + 18.166 MethodTable, masing-masing
   dengan alamat runtime.
2. Disassembler kecil berbasis Iced (`scratchpad/aot/AotScan`) mencari instruksi `lea reg,[rip+X]` yang
   merujuk alamat string itu, lalu membongkar fungsi pemiliknya memakai tabel `.pdata`.
3. Fungsi ditemukan lewat string unik (mis. `", Kp = "` → `PrintMembers` → `ToString` → MethodTable →
   lokasi `new PerfectVisualReelTuning()`), bukan lewat nama method (nama method tidak disimpan).

## Sudah dibuat sama persis (fase ini)

| Bagian | Asli | SupaGPO sekarang |
|---|---|---|
| Sumber data reel | Memori: `PlayerGui/FishingUIBill/Frame/{InfoText,Player,Goal}`, UDim2 `Position.Y.Scale` + `Size.Y.Scale` (0x14050DD70) | `FishingUiReader` (port langsung, termasuk validasi skala 0..1 dan offset Y = 0) |
| Selesai minigame | `InfoText` tampil dan teksnya "Fishing completed"/"fishing complete" (0x14050E3B0) | `FishingUiReader.IsCompletedText` |
| Pengendali reel | `PerfectVisualReelController`: Warmup 0,2 s → Edge recovery → Hard correction → PID + prediksi + Center pulse / Fine tracking (0x1404EB840, 0x1404EBCD0, 0x1404EBE80) | `PerfectVisualReelController` (terjemahan instruksi per instruksi) |
| Nilai tuning | 30 field, default dari konstruktor 0x1404EDD40; engine menyalakan `UsePrediction` | `PerfectVisualReelTuning` (nilai identik) |
| Irama tracking | `Task.Delay(8)` | `TrackPollMs = 8` |
| Klik | Tombol hanya ditekan/dilepas saat keputusan berubah (0x14052F010) | sama |
| UI beku | Tanpa gerakan > 0,0001 selama 8 s → lepas klik + reset tracker 500 ms, poll 25 ms | sama |
| Cast | Tahan 350 ms ("350 ms cast dispatched") | default `CastClickMs = 350` (preferensi lama dimigrasi) |
| Watchdog gigitan | 17 s | default `BiteTimeoutSec = 17` (preferensi lama dimigrasi) |
| Notifikasi spawn fruit | regex asli, tanpa replay saat start, dedup | `FruitSpawnNotifier` (Fase 2) |

Catatan: deteksi piksel lama tetap ada sebagai cadangan, hanya dipakai bila `FishingUIBill` belum pernah
terlihat (mis. GPO mengganti nama UI-nya).

## Berbeda / belum ada (prioritas)

| # | Fitur asli (bukti string) | Status SupaGPO |
|---|---|---|
| 1 | Penanganan setelah tangkapan | **Selesai**: gerbang cast asli (0x140521FE0): UI hilang ≥300 ms, lempar lagi 3 s setelah UI hilang; watchdog 17 s dari cast |
| 2 | Pemilihan bait (Legendary dulu, lalu Common) | **Selesai**: `FishingBaitGui` + `FishingBaitSelector` (0x14050D0B0, 0x14051D320): klik tombol bait setelah stabil 250 ms, jeda 600 ms |
| 3 | Refill Common bait | **Selesai**: `CommonBaitRefill` (0x140509CD0): Legendary 0 dan Common < 10 → E di prompt "Common Fish Bait / 45 Peli" → dialog → ketik jumlah (batas "MAX: n") → buy → tunggu jumlah naik |
| 4 | Auto Craft dipicu Legendary bait habis ("Simulate empty Legendary bait…"), baca daftar & jumlah legendary fish ("reading legendary fish", "Legendary fish list needs scrolling", "Legendary fish count did not decrease", "Craft more bait types", "Crafting batch limit reached") | Sebagian: jalan/rute/klik Craft Selected ada, pemicu tiap N tangkapan, tanpa membaca daftar ikan |
| 5 | Kamera tersimpan: `CaptureFishingCamera`/`RestoreFishingCamera`, zoom, "Camera did not respond to mouse alignment", "Saved fishing camera could not be aligned accurately" | Arah kamera disimpan tapi tidak dipulihkan |
| 6 | "Saved cast position is covered" (cek posisi kursor cast tertutup UI) | Tidak ada |
| 7 | Respawn saat memancing: "Fishing stopped · character respawned; return to the fishing spot" | Hanya di Auto Craft |
| 8 | Auto buy Legendary bait di Trading Hub (`BaitAutoBuy`, `LegendaryRefill`); "Requires the Common Fish Bait vendor nearby. Disabled while Trading Hub auto refill is enabled." | Tidak ada (butuh rute) |
| 9 | Buka chest + simpan fruit (`ChestStatus`, `ChestAccept`, "Store fruits after opening", "Search fruits", "Select fruits") | Tidak ada (butuh GUI dump inventory) |
| 10 | Gura / Auto Ability: `GuraEnabled`, `GuraSlot`, `GuraCooldownSeconds`, `AbilityKey`, "After damage, equip the selected slot and press the chosen ability key for 3 seconds." | Tidak ada |
| 11 | Ringkasan run ke webhook: "Run summary", `SummaryMinutes`, `Summaries` | Tidak ada. Checkbox Started/Stopped/Catch di SupaGPO belum tersambung ke apa pun dan tidak ada di aslinya |
| 12 | Halloween trick-or-treat: pintu (64 approach, "Finding nearest available door by road…"), candy basket, Witch shop, "Haunted Seeking Pumpkin", `geometry.jsonl` | Tidak ada (Fase 4) |
| 13 | Uji alat: "Test buying", "Chest test", route test | Hanya Test bait refill |
| 14 | Kegagalan baca berulang: "Reconnecting fishing reader after repeated read failures" (delay 250 ms) | Diperkirakan: SupaGPO mengakhiri reel setelah 3 s gagal baca |

Sengaja tidak di-port (aturan proyek): login Discord/lisensi AE, kanal YouTube, offsets dari Astro Launcher
(SupaGPO mengunduh offsets sendiri).

## Langkah berikut yang disarankan

Urutan dampak terbesar untuk kemiripan memancing: #1 (settle setelah tangkapan) → #2 dan #3 (bait dari GUI)
→ #5 (kamera) → #4 (craft dipicu bait habis). Semuanya bisa dibongkar dengan cara yang sama (string unik →
fungsi). #9 dan #10 juga bisa dibongkar dari kode; verifikasi nama GUI-nya tetap paling cepat lewat GUI dump.

## Riset: jual ikan otomatis di Fish Buyer (2026-12-02, belum diimplementasikan)

Diverifikasi langsung dari memori game:

* NPC: `Workspace/NPCs/Fish Buyer/UpperTorso/Prompt` (ProximityPrompt, ObjectText "Fish Buyer", ActionText
  "Interact", tombol T), posisi sekitar (78,6; 4,3; -1409,0). NPC lain: Blacksmith Sen (93,7; 11,3; -1284,7).
* Dialog: `PlayerGui/NPCCHAT/Frame` "If you have any fishes I would be happy to take them" → `go` = Sure,
  `stop` = No thanks; lalu "Lets see what you got!" dengan tombol "..." untuk menutup bar dialog.
* Toko: `PlayerGui/FishSellerGui/Main/Items/List` (ScrollingFrame, bisa di-scroll). Per ikan: Frame bernama ikan
  → `Price` ("2283 Peli"), `Sell` (Sell [1]), `SellAll`, `Display/<ikan>/Amount` ("x28").
* Rarity = warna `Display/<ikan>/ItemName/ItemRare` (UIGradient). ColorSequence: pointer di +0xF0, jumlah titik
  (int) di +0xF8, tiap titik 20 byte {time, r, g, b, envelope}:
  - Common: putih → putih (Tigerfin)
  - Rare: putih → cyan (0,1,1) (Fangfish, Crimson Snapper, Zebra Ribbon Angelfish, Exotic Tigerfin,
    Crimson Polka Puffer, Candy Corn Squid)
  - Legendary: 8 titik pelangi (Jack-O'-Bite, Golden Tigerfin), jangan dijual
  - Ungu (0,67;0,67;1)→(0,33;0,33;1): Skeletal Shark, rarity belum diketahui → simpan
  - Acuan game: `ReplicatedStorage/Modules/RichText/Folder/{Common,Rare,Legendary}`.
* Peli: `PlayerGui/HUD/Main/Peli/TextLabel` ": 12,663". Target pengguna: maksimal 1.000.000 Peli.

Rencana: saat start (sebelum cek bait) dan setiap N tangkapan → jalan ke Fish Buyer → T → Sure → tutup bar "..." →
untuk tiap ikan Common/Rare: Sell All bila Peli + harga × jumlah ≤ 1.000.000, selain itu Sell [1] selama muat →
scroll list bila tombol di luar area List → tutup toko (X) → lanjut alur biasa.
