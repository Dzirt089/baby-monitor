# План: починка доставки настроек Parent → Child, гейт передачи по плачу, шумоподавление, индикация Child

Спека: `docs/superpowers/specs/2026-12-23-parent-settings-delivery-fix-design.md`.

Порядок — TDD (RED → GREEN), веер субагентов; каждый шаг — отдельный подагент/роль.

1. RED (Application, доставка): тесты координатора на периодический повтор `Settings`
   независимо от аудиокадров (fake `TimeProvider`); повтор до `SettingsAck`; подписка Child на
   `SettingsReceived` до старта control pump (ранний `Settings` не теряется); применение
   настроек в ветке тишины/паузы; ошибка отправки `SettingsAck` не завершает сессию;
   обновление снимка store при смене `CryAiEnabled`.
2. RED (Application, плач/гейт): `CryTransmitGate` — confirmed включает, hold 10 с после
   последнего confirmed, disabled/unavailable → всегда включено; `CryDetector` на Child
   получает сырой PCM; Child не вызывает `SendAudioAsync` при закрытом гейте; Parent не
   тревожит при закрытом гейте + свежем `CryState` и тревожит при пропаже `CryState`.
3. RED (Application, шумоподавитель): тесты `ChildAudioProcessor`/нового подавителя —
   стационарный шум ослабляется, громкий сигнал проходит, переходы плавные, при
   `AutoCalibrate=false` подавления нет, нет аллокаций на кадр.
4. GREEN (Application): реализовать цикл отправки `Settings` и подписки Child; `CryTransmitGate`;
   применение настроек во всех ветках; сырой PCM в детектор; новый шумовой подавитель;
   Child-поля в `MediaSessionSnapshot` и фабрике; правки `SessionHealth`/watchdog для
   «гейт закрыт»; `AudioDetectionSettingsStore`.
5. GREEN (App/UI): строка индикации на Child (`MonitoringActivity`, `strings.xml`,
   contentDescription, theme light/night); диагностика; guard-тесты строк/ресурсов.
6. Проверки: `dotnet build BabyMonitor.slnx -c Release` (0 warnings/0 errors);
   `dotnet test BabyMonitor.slnx --no-build -c Release` (все зелёные);
   `dotnet format BabyMonitor.slnx --verify-no-changes --no-restore` на копии без
   `global.json`; `dotnet list ... package --vulnerable --include-transitive`;
   `git diff --check`.
7. Независимое ревью (субагент), исправление замечаний, повторный полный прогон.
8. Документация: CHANGELOG/DECISIONS/TASK/device-checklist (без объявления device-PASS);
   версия/коммит/пуш/релиз — по отдельному указанию владельца.
