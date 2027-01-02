# Roadmap: Радионяня (Baby Monitor)

**Обновлено**: 2027-01-02
**Текущая фаза**: v0.7.14 (versionCode 714, 2027-01-02; build 0/0, 1656/1656 тестов; экран «Настройки» с разделом «Настройка батареи» («Работа в фоне», «Автозагрузка», «Косвенный запуск»), мастер настройки батареи при первом запуске после обучения и выбор темы «Как в системе / Светлая / Тёмная»; новых разрешений нет; ранее в v0.7.13 — устойчивость Parent в фоне при ИИ плаче: тишина keepalive при закрытом гейте, нефатальный CryState pump, CryDetector без холостого инференса, PARTIAL_WAKE_LOCK на время активной сессии; ранее в v0.7.12 — ducking по фактическому PCM и устойчивость control-write Parent); окно «О программе» с шарингом ссылки на последний релиз, исправленная доставка настроек Parent → Child и гейт передачи по плачу, шумоподавитель и индикация Child); Phase 0–3 выполнены (v0.6.0, звонки и ducking); «Семейный продукт» (2026-12-16) реализован (docs/superpowers/specs/2026-12-16-family-product-design.md); «Семейный продукт — золотой стандарт» (2026-12-17, 43 находки аудита) — код и автотесты готовы, частичный device-прогон v0.7.1 на двух устройствах, установка v0.7.3 и одно-устройственный прогон 2026-12-17 (`docs/operations/device-test-results-2026-12-17.md`) зафиксированы, остальные device-проверки §F–§L ожидают владельца (не заявлены PASS); аудит 2026-12-24 по золотому стандарту коммерческой продуктовой инженерии — исправления внесены, независимый финальный аудит и device-проверка ожидают владельца; 007 device hardening — In Progress; 008 release readiness / Store-этап — owner-gated и отложен по решению владельца; 009 auto-update — In Progress
**Ранее**: v0.3.1 подтверждена на двух реальных Huawei (слышимость подтверждена владельцем, 2026-11-08); v0.4.7 — 10 s Wi-Fi flap → auto-recovery 26 s (T053 retest PASS); репозиторий публичный по решению владельца

**В v0.7.14 (versionCode 714, 2027-01-02):** реализована доработка
«Настройки: Настройка батареи, мастер первого запуска и выбор темы» — отдельный экран
«Настройки» с карточкой батареи («Работа в фоне», «Автозагрузка», «Косвенный запуск»),
мастер настройки батареи при первом запуске после обучения и выбор темы «Как в системе /
Светлая / Тёмная»; build 0/0, 1656/1656 тестов; device-проверки ожидают владельца (чеклист §P),
статус PASS не заявляется.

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
| 007-device-hardening | In Progress | Устойчивость к OEM-ограничениям, audio focus/route, выключенному экрану | Huawei nova Y90+nova 13 Pro (Android 12): pairing/звук(owner)/reconnect/screen-off/Stop — PASS; v0.4.0: heartbeat + ParentLossAlarm + telemetry counters реализованы (502/502 tests), device-проверка v0.4.0 — BLOCKED (adb nova 13 Pro после reboot); осталось: calls/BT/route, 8h soak, 100 циклов, battery без зарядки, TalkBack, camera, LAN hardening, OEM-матрица; «Семейный продукт — золотой стандарт» (2026-12-17): код/тесты готовы, актуально build 0/0 и 1606/1606 тестов (v0.7.8 + аудит 2026-12-24), частичный device-прогон v0.7.1 и одно-устройственный прогон 2026-12-17 зафиксированы, device-проверка §F–§L ожидает владельца | [spec](../../.specify/specs/007-device-hardening/spec.md) | planned PR; device results 2026-11-08, 2026-12-17 |
| 009-app-auto-update | In Progress | Проверка/скачивание/установка обновлений из публичных GitHub Releases | Manifest+APK в Releases, in-app update check (кнопка/при запуске), SHA-256+signature verify, PackageInstaller, любая сеть (Wi-Fi/мобильная), 24h, отключаемо; device-test | [spec](../../.specify/specs/009-app-auto-update/spec.md) | planned PR; ADR-0012 |
| 008-release-readiness | In Progress | Release readiness и distribution | Phase 3 доки/store/AAB готовы (privacy, terms/disclaimer, store-досье, store-release-runbook, AAB dry-run/signed artifacts, 008 exit report); release-runbook дополнен rollback/hotfix/incident/post-release smoke; остались owner-gated пункты: signing-chain runbook/rotation (owner), license decision (owner), distribution decision/Play/major (owner-gated); см. docs/operations/008-exit-report.md | [spec](../../.specify/specs/008-release-readiness/spec.md) | v0.2.0/v0.3.0/v0.3.1 releases, v0.7.8 (0d73106); Phase 3 (b323b78, 9fd3cf3, 9dc141f) |

## Правила статусов

- **Proposed** — есть идея, spec ещё не принята; до готовности spec и ADR не начинается реализация.
- **Ready** — spec/plan/tasks/checklist приняты, зависимости выполнены.
- **In Progress** — работа идёт; задачи отмечаются в tasks.md.
- **Blocked** — внешний блокер; причина фиксируется в отчёте/issue.
- **Done** — exit criteria подтверждены фактическими проверками.

## Ближайший шаг

**v0.2.0 / v0.3.0 / v0.3.1 … v0.7.8** опубликованы как GitHub Releases (signed APK + SHA-256;
v0.7.8 — `main` 0d73106). **v0.3.1 подтверждена на двух реальных устройствах владельца**
(Huawei nova Y90 + nova 13 Pro, Android 12): сопряжение, передача звука (**владелец подтвердил
слышимость**), MediaFlowing, reconnect Wi-Fi, выключенный экран, чистый Stop — PASS; результаты:
docs/operations/device-test-results-2026-11-08.md. Одно-устройственный прогон 2026-12-17 —
docs/operations/device-test-results-2026-12-17.md (парные сценарии NOT RUN — нужно второе устройство).

**Семейный продукт (2026-12-16)** реализован: ack тревоги на экране, подтверждение Stop,
KeepScreenOn/статус батареи, пошаговое сопряжение, доступность live-region, edge-to-edge и
навигационная панель, человекочитаемая диагностика, прогресс обновления и инженерные фиксы
надёжности; Store-этап по аудиту [docs/superpowers/specs/2026-12-15-phase3-store-readiness-design.md](../superpowers/specs/2026-12-15-phase3-store-readiness-design.md)
отложен владельцем.

**Семейный продукт — золотой стандарт (2026-12-17, аудит [docs/superpowers/specs/2026-12-16-family-product-gold-audit.md](../superpowers/specs/2026-12-16-family-product-gold-audit.md), 43 находки)**
— код и автотесты готовы: бесконечный bounded-reconnect установленной сессии (D1), grace-таймаут
первого кадра (D2), backoff аудиоустройств во время звонка (D3), RMS-детектор с 5 пресетами
чувствительности и авто-калибровкой (D4/D13), оффлайн-нейродетектор плача YAMNet INT8 в APK с
DSP-fallback (D14), Opus FEC/валидация/телеметрия (D11/F42), DND/full-screen тревога (D6),
возврат в активную сессию, ночной режим, Child-индикатор, Back-guard, ActionBar insets, строки
сервиса в `strings.xml`, декомпозиция координатора, guard-тесты и CI-порог покрытия 60 % (D12).
Актуальное состояние v0.7.8 (`main` 0d73106 + аудит 2026-12-24): build 0/0, 1606/1606 тестов (Domain 48,
Application 891, Infrastructure 350, Architecture 317); добавлены окно «О программе», доставка
настроек Parent → Child (signaling v2) и гейт передачи по плачу. Частичный парный device-прогон
v0.7.1 выполнен на Huawei BTK-W09 + CTR-LX1 (подробности и ограничения — TASK.md), одно-устройственный
прогон 2026-12-17 — `docs/operations/device-test-results-2026-12-17.md`; остальные device-проверки
§F–§L и исправлений 2026-12-22 ожидают владельца (F06, F10, F36–F40, а также замеры F09/F42/D13/D14).

**Ближайший шаг — закрытие 007 и owner-gated решений 008:** device-матрица 007
([spec](../../.specify/specs/007-device-hardening/spec.md)) — звонки/audio focus, Bluetooth/наушники,
8h soak, 100 reconnect-циклов, battery без зарядки, TalkBack, camera↔camera, OEM-матрица (может
остаться частичной/BLOCKED без устройств) и прогон чеклиста §F–§L на v0.7.8. Документы 008
([spec](../../.specify/specs/008-release-readiness/spec.md)) подготовлены (Phase 3, runbooks,
exit report); открыты owner-gated решения: лицензия проекта, видимость/публикация, Play/major-версия,
ротация signing secrets, Store approval. Публичные действия, secrets/keystore, удаление
тегов/релизов/веток — только по явному «да» владельца.
