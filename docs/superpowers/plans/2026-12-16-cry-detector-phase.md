# План Task 6A — оффлайн-нейросетевой детектор плача (D14)

**Спека:** `docs/superpowers/specs/2026-12-16-family-product-gold-audit.md` (D14)
**Бриф:** `.superpowers/sdd/2026-12-16-family-product-gold/task-6A-brief.md`
**Ветка:** `feature/gold-standard`

## Модель (asset)

- Источник: YAMNet ONNX (Google YAMNet, `zeropointnine/yamnet-onnx`, Apache-2.0),
  <https://huggingface.co/zeropointnine/yamnet-onnx> — сырьевой `waveform` float32 на входе,
  выход `output_0` `[n, 521]` (AudioSet). Квантован динамически в INT8
  (`onnxruntime.quantization.quantize_dynamic`, `QUInt8` веса) → `cry_yamnet_int8.onnx`.
- Классы: `cry_labels.txt` — 521 отображаемое имя в порядке `yamnet_class_map.csv`;
  индекс `Baby cry, infant cry` ищется по карте меток (не захардкожен).
- Размещение: `src/BabyMonitor.App/Assets/cry_yamnet_int8.onnx`, `src/BabyMonitor.App/Assets/cry_labels.txt`.
- Контракт в `CryModelAssets`: `InputName = "waveform"`, `OutputName = "output_0"`,
  `WindowSamples = 15_600`, `CryClassIndex` — из меток, SHA-256 модели и меток.

## Код

1. Application:
   - `Abstractions/Audio/ICryClassifier.cs`, `ICryDetectionSettings.cs`.
   - `Media/AudioSensitivityPreset.cs`: `GetCryThresholds(preset)`.
   - `Media/CryAttentionPolicy.cs`: гистерезис, подтверждение N, NaN→0, `UpdateThresholds`, `Reset`.
   - `Media/Pcm48kTo16kResampler.cs`: FIR (Blackman sinc, 65 отводов, fc 7 кГц), децимация 3:1,
     `WindowSamples48k = 46_800`, `ResampleWindow` → 15_600 float32 в [-1, 1].
   - `Media/CryDetector.cs`: ring buffer 46 800 сэмплов, `PushFrame`, фоновый цикл 200 мс,
     `AnalyzeOnceAsync`, кулдаун 5 с после ошибки, `IsAvailable/IsReady/LastProbability/IsCryConfirmed`.
   - `Media/MonitoringMediaCoordinator.cs`: опциональные `cryClassifier`, `crySettings`; для Parent
     создать `CryDetector`, `PushFrame` после `Decode`, комбинировать `attention` по формуле брифа,
     освобождать детектор в `finally`; без classifier — прежнее поведение.
2. Infrastructure: `Audio/OnnxCryClassifier.cs` + `OnnxCryModelContract`; `Microsoft.ML.OnnxRuntime` 1.20.1.
3. App: `Composition/CryModelAssets.cs` (asset-байты один раз, `AssetManager`, без сети),
   `Composition/MediaSessionFactory.cs` — создать `OnnxCryClassifier` (при ошибке — null/DSP-only),
   передать в координатор.

## Тесты

- `CryAttentionPolicyTests`, `Pcm48kTo16kResamplerTests`, `CryDetectorTests` (Application.Tests).
- `OnnxCryClassifierTests` (Infrastructure.Tests, реальный asset).
- Coordinator: 4 сценария Parent с ИИ.
- `CryModelAssetTests` (Architecture): asset/SHA/метка/нет сети.
- `dotnet build -c Release` 0/0, полный `dotnet test`, `git diff --check`, коммит.

## Документация

`docs/product/cry-model-card.md`, `THIRD-PARTY-NOTICES.md`, спека 2026-12-14 §6,
`docs/operations/device-test-checklist-v0.3.0.md` (§G/новый пункт).
