# План: настройки Parent → Child, протокол v2, авто-калибровка, индикация

Спека: `docs/superpowers/specs/2026-12-22-parent-settings-child-delivery-design.md`.

1. RED (Application): `AudioDetectionSettingsSnapshot`/`CrySignal` валидация; `ChildAudioProcessor`
   — усиление 5 пресетов, клиппинг, адаптивный гейт (обучение фона, ослабление, выключенный
   auto-calibrate); `AudioLevelDetector` — новая формула `max(пресет, фон+12+смещение)`,
   различимость пресетов при фоне ≥ −36 dBFS, обучение при громком фоне; `DiagnosticsReportBuilder`
   и `MediaSessionSnapshot` (новые Parent-only поля); `IRealtimeTransportSession`-фейки.
2. RED (Infrastructure): кодек payload Settings/SettingsAck/CryState/CryStateAck; протокол v2
   (`CurrentVersion == 2`, новые `SignalingFrameType`/`SignalingMessageKind`, лимиты); loopback
   отправка/приём, malformed → `SignalingProtocolException`; v1-peer получает UnsupportedVersion.
3. RED (Application coordinator): Parent отправляет `Settings` после connect и на изменение
   (включая CryAiEnabled), `SettingsAckReceived` → `PeerConfirmedSettings`; Child применяет
   настройки к PCM до encode, шлёт `SettingsAck`, `CryState`; Parent шлёт `CryStateAck`,
   объединяет attention с Child-ИИ; snapshot полей и сбросы.
4. GREEN (Application): `AudioDetectionSettingsSnapshot`, `CrySignal`, `ChildAudioProcessor`,
   `AudioSensitivityPresets.GetCaptureGain`, порт `IRealtimeTransportSession`, координатор
   (Parent/Child циклы, `CombineAttention`), `MediaSessionFactory` (классификатор для обеих ролей),
   `AudioLevelDetector`, `MediaSessionSnapshot`/Publishing, `DiagnosticsReportBuilder`,
   `AudioDetectionSettingsStore` volatile.
5. GREEN (Infrastructure): протокол v2, `ControlPayloadCodec`, `TlsSignalingConnection`,
   `SipsorceryRealtimeTransportSession` (новые методы/события, `ControlPumpAsync`).
6. GREEN (App/UI): `activity_monitoring.xml` бейдж «Тихо/Громкий звук/Плач», drawable/цвета
   (light/night), строки, `MonitoringActivity.Render`; `DiagnosticsActivity` — строки Child.
   Guard-тесты ресурсов/строк/доступности обновить осознанно.
7. Проверки: `dotnet build BabyMonitor.slnx -c Release`, `dotnet test BabyMonitor.slnx --no-build
   -c Release`, format-check на копии без `global.json`, vuln scan, `git diff --check`.
8. Независимое ревью (субагент), исправления, повторный прогон.
9. Версия 0.7.7 (707), CHANGELOG/README/roadmap/DECISIONS/device-checklist/TASK; коммит, push,
   тег `v0.7.7`, контроль CI и Release workflow (при ошибках — исправлять).
