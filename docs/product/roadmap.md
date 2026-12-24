# Roadmap: Радионяня (Baby Monitor)

**Обновлено**: 2026-12-22
**Текущая фаза**: v0.7.8 (2026-12-23; build 0/0, 1409/1409 тестов; окно «О программе» с шарингом ссылки на последний релиз, исправленная доставка настроек Parent → Child и гейт передачи по плачу, шумоподавитель и индикация Child); Phase 0–3 выполнены (v0.6.0, звонки и ducking); «Семейный продукт» (2026-12-16) реализован (docs/superpowers/specs/2026-12-16-family-product-design.md); «Семейный продукт — золотой стандарт» (2026-12-17, 43 находки аудита) — код и автотесты готовы, частичный device-прогон v0.7.1 на двух устройствах и установка v0.7.3 на устройствах зафиксированы в TASK.md, остальные device-проверки §F–§I ожидают владельца (не заявлены PASS); 007 device hardening — In Progress; 008 release readiness / Store-этап — owner-gated и отложен по решению владельца; 009 auto-update — In Progress
**Ранее**: v0.3.1 подтверждена на двух реальных Huawei (слышимость подтверждена владельцем, 2026-11-08); v0.4.7 — 10 s Wi-Fi flap → auto-recovery 26 s (T053 retest PASS); видимость репозитория — по решению владельца

Допустимые статусы milestone: Proposed, Ready, In Progress, Blocked, Done.
Источники истины: этот файл (milestone status), спецификации в .specify/specs, задачи в tasks.md,
GitHub Issues/PR и CI. Отдельные PROGRESS/STATUS файлы не ведутся.

| Milestone | Status | Goal | Exit criteria | Feature spec | GitHub issue/PR |
|---|---|---|---|---|---|
| 000-bootstrap | Done | Создать воспроизводимый фундамент репозитория и CI/CD | Solution, каркас, docs/ADR, CI (run success), release-by-tag с secrets gate, private repo; environment release + signing secrets + keystore подготовлены | [spec](../../.specify/specs/000-bootstrap/spec.md) | PR #1–#4 merged |
| 001-audio-transport-spike | Done | Проверить media-транспорт на device matrix | IRealtimeTransport + contract suite; ADR-0005 Accepted; SIPSorcery 10.0.17; media-адаптер реализован в 005 и подтверждён на реальных Huawei (v0.3.1: MediaFlowing, owner-confirmed звук). Полная OEM-матрица — 007 | [spec](../../.specify/specs/001-audio-transport-spike/spec.md) | PR #4/#6/#7 merged; v0.3.1 |
| 002-device-discovery | Done | NSD/DNS-SD advertise/discover/resolve в LAN + понятные ошибки | Порты/contract/privacy tests; Android NSD adapter; обнаружение Child↔Parent проверено на реальных Huawei (v0.3.1, оба в одном LAN). Guest Wi-Fi/AP isolation — 007 | [spec](../../.specify/specs/002-device-discovery/spec.md) | PR #8 merged; v0.3.1 |
| 003-foreground-monitoring | Done | Foreground service для Child (microphone) и Parent (mediaPlayback) с постоянным уведомлением | Контракт/сервис/уведомление/Stop/FGS-типы; проверено на Android 12 Huawei: FGS, «Звук передаётся», screen-off 12 c, Stop снимает уведомление/AudioTrack. Android 13+/14+ Doze/permission flows — 007 | [spec](../../.specify/specs/003-foreground-monitoring/spec.md) | PR #9 merged; v0.3.1 |
| 004-secure-pairing | Done | Pairing token/QR, подтверждение ключей, verification code, trusted store в Keystore | Threat model + protocol + Android Keystore/trusted store + tests; end-to-end pairing на двух реальных Huawei: одинаковый code 848016, trusted store обоих, DER/P1363 interop. Camera↔camera на реальных устройствах — 007 (использован QR paste fallback) | [spec](../../.specify/specs/004-secure-pairing/spec.md) | PR #10/#11 merged; v0.3.1 |
| 005-session-reliability | Done | Автоматическое переподключение, health model, локальная тревога Parent | Phase 1: MonitoringSession КА, reconnect policy, SessionHealthMonitor, ParentLossAlarm + unit-тесты (merged); Phase 2: ADR-0007 Accepted; signaling/TLS+pinning/identity assertion, SIPSorcery media/Opus/DTLS-SRTP, Android audio, coordinator+FGS/UI — v0.3.0/0.3.1; device verification 2026-11-08: pairing, **слышимость подтверждена владельцем**, reconnect Wi-Fi, screen-off, Stop; heartbeat/ParentLossAlarm/telemetry — 007 | [spec](../../.specify/specs/005-session-reliability/spec.md) | PR #12/#16 merged; v0.3.0/v0.3.1 |
| 006-parent-child-ui | Done | Экраны выбора роли, сопряжения, состояния, диагностики; MVVM | Phase 1 (merged): ADR-0006 Accepted, role selection, MonitoringActivity start/stop/status, permission bridge; Phase 2: pairing UI/QR (офлайн-обмен QR Child↔Parent), verification code, trusted devices (forget/re-pair), camera scan (ADR-0011 ZXing.Net), diagnostics screen, ViewModels, a11y/l10n; media/audio реализованы в 005; pairing UI на двух реальных Huawei (paste fallback) подтверждён, camera scan — emulator + 007 | [spec](../../.specify/specs/006-parent-child-ui/spec.md) | PR #13/#14 merged; v0.3.1 |
| 007-device-hardening | In Progress | Устойчивость к OEM-ограничениям, audio focus/route, выключенному экрану | Huawei nova Y90+nova 13 Pro (Android 12): pairing/звук(owner)/reconnect/screen-off/Stop — PASS; v0.4.0: heartbeat + ParentLossAlarm + telemetry counters реализованы (502/502 tests), device-проверка v0.4.0 — BLOCKED (adb nova 13 Pro после reboot); осталось: calls/BT/route, 8h soak, 100 циклов, battery без зарядки, TalkBack, camera, LAN hardening, OEM-матрица; «Семейный продукт — золотой стандарт» (2026-12-17): код/тесты готовы (1018/1018 на 2026-12-17; 1198/1198 после аудита, фикса Release workflow и дизайна 2026-12-22), device-прогон §F–§I ожидает владельца | [spec](../../.specify/specs/007-device-hardening/spec.md) | planned PR; device results 2026-11-08 |
| 009-app-auto-update | In Progress | Проверка/скачивание/установка обновлений из публичных GitHub Releases | Manifest+APK в Releases, in-app update check (кнопка/при запуске), SHA-256+signature verify, PackageInstaller, любая сеть (Wi-Fi/мобильная), 24h, отключаемо; device-test | [spec](../../.specify/specs/009-app-auto-update/spec.md) | planned PR; ADR-0012 |
| 008-release-readiness | In Progress | Release readiness и distribution | Phase 3 доки/store/AAB готовы (privacy, terms/disclaimer, store-досье, store-release-runbook, AAB dry-run/signed artifacts, 008 exit report); остались owner-gated пункты: signing-chain runbook/rotation (owner), license decision (owner), distribution decision/Play/major (owner-gated), incident/rollback docs; см. docs/operations/008-exit-report.md | [spec](../../.specify/specs/008-release-readiness/spec.md) | v0.2.0/v0.3.0/v0.3.1 releases; Phase 3 (b323b78, 9fd3cf3, 9dc141f) |

## Правила статусов

- **Proposed** — есть идея, spec ещё не принята; до готовности spec и ADR не начинается реализация.
- **Ready** — spec/plan/tasks/checklist приняты, зависимости выполнены.
- **In Progress** — работа идёт; задачи отмечаются в tasks.md.
- **Blocked** — внешний блокер; причина фиксируется в отчёте/issue.
- **Done** — exit criteria подтверждены фактическими проверками.

## Ближайший шаг

**v0.2.0 / v0.3.0 / v0.3.1** опубликованы как GitHub Releases (signed APK + SHA-256). **v0.3.1
подтверждена на двух реальных устройствах владельца** (Huawei nova Y90 + nova 13 Pro, Android 12):
сопряжение, передача звука (**владелец подтвердил слышимость**), MediaFlowing, reconnect Wi-Fi,
выключенный экран, чистый Stop — PASS; результаты:
docs/operations/device-test-results-2026-11-08.md.

**Семейный продукт (2026-12-16)** реализован: ack тревоги на экране, подтверждение Stop,
KeepScreenOn/статус батареи, пошаговое сопряжение, доступность live-region, edge-to-edge и
навигационная панель, человекочитаемая диагностика, прогресс обновления и инженерные фиксы
надёжности; Store-этап по аудиту `store-readiness-audit-2026-12-16.md` отложен владельцем.

**Семейный продукт — золотой стандарт (2026-12-17, аудит `family-product-audit-2026-12-16.md`, 43 находки)**
— код и автотесты готовы: бесконечный bounded-reconnect установленной сессии (D1), grace-таймаут
первого кадра (D2), backoff аудиоустройств во время звонка (D3), RMS-детектор с 5 пресетами
чувствительности и авто-калибровкой (D4/D13), оффлайн-нейродетектор плача YAMNet INT8 в APK с
DSP-fallback (D14), Opus FEC/валидация/телеметрия (D11/F42), DND/full-screen тревога (D6),
возврат в активную сессию, ночной режим, Child-индикатор, Back-guard, ActionBar insets, строки
сервиса в `strings.xml`, декомпозиция координатора, guard-тесты и CI-порог покрытия 60 % (D12).
Build 0/0, 1018/1018 тестов на 2026-12-17, 1198/1198 после исправлений аудита, Release workflow и дизайна 2026-12-22;
частичный парный device-прогон v0.7.1 выполнен на Huawei BTK-W09 + CTR-LX1 (подробности и
ограничения — TASK.md), остальные device-проверки §F–§I и исправлений 2026-12-22 ожидают
владельца (F06, F10, F36–F40, а также замеры F09/F42/D13/D14).

**Дальше — 007** ([spec](../../.specify/specs/007-device-hardening/spec.md)): control heartbeat +
ParentLossAlarm + telemetry counters + LAN hardening (H1/H2/H5), звонки/audio focus, Bluetooth/
наушники, 8h soak, 100 reconnect-циклов, battery без зарядки, TalkBack, camera↔camera, OEM-матрица
(последняя может остаться частичной/BLOCKED без устройств). После 007 — 008
([spec](../../.specify/specs/008-release-readiness/spec.md)): signing-chain runbook, license/privacy/
disclaimer, решение владельца по видимости/Play/major-версии. Публичные действия, secrets/keystore,
удаление тегов/релизов/веток — только по явному «да» владельца.