# Радионяня (Baby Monitor)

Android-приложение, которое соединяет два телефона в одной локальной Wi-Fi сети и передаёт звук
от детского устройства к родительскому без обязательного облачного backend.

> **Статус: v0.7.14 (2027-01-02; экран «Настройки» с «Настройкой батареи» («Работа в фоне», «Автозагрузка», «Косвенный запуск»), мастер настройки батареи при первом запуске после обучения и выбор темы «Как в системе / Светлая / Тёмная»; тег v0.7.14): build Release 0 warnings/0 errors, 1656/1656 автотестов (Domain 48, Application 909, Infrastructure 366, Architecture 333; device-проверки новых изменений НЕ выполнялись — ожидают владельца, чеклист §P). Частичный парный device-прогон v0.7.1 выполнен (Huawei BTK-W09 Parent + Huawei CTR-LX1 Child, Android 12): сопряжение, мониторинг и звук, reconnect, тревога/«Понял», screen-off, права Parent без RECORD_AUDIO, ночной режим — подробности и ограничения в `TASK.md`; v0.7.3 установлен на Parent BTK-W09, Child CTR-LX1, Honor YAL-L21 (Android 10) и два Huawei MIS-LX9 (Android 12) — см. `TASK.md`; одно-устройственный прогон 2026-12-17 — `docs/operations/device-test-results-2026-12-17.md`. Device-проверки новых исправлений аудита 2026-12-22 НЕ выполнялись; звонки/ducking/ИИ плача на реальном плаче/Bluetooth/8h soak/100 циклов/battery/TalkBack/OEM — ожидают владельца по чеклисту `docs/operations/device-test-checklist-v0.3.0.md` §F–§P. Передача звука подтверждена владельцем на двух реальных устройствах (v0.3.1).**
> «Семейный продукт — золотой стандарт» (2026-12-17, аудит [docs/superpowers/specs/2026-12-16-family-product-gold-audit.md](docs/superpowers/specs/2026-12-16-family-product-gold-audit.md), 43 находки):
> установленная сессия переживает длительную потерю сети и серию переподключений без terminal Failed
> до явного Stop (D1), grace-таймаут первого кадра на reconnect (D2), backoff аудиоустройств во время
> звонка (D3), RMS-детектор с гистерезисом, 5 пресетов чувствительности и авто-калибровкой фона (D4/D13),
> оффлайн-нейродетектор плача YAMNet INT8 в APK с DSP-fallback (D14, см.
> [docs/product/cry-model-card.md](docs/product/cry-model-card.md)), Opus FEC/валидация/телеметрия потерь,
> тревога в DND и full-screen intent при явном разрешении (D6), возврат в активную сессию из
> уведомления и главного экрана, ночной режим экрана (D7), локальный индикатор Child (D8),
> явная ошибка при нескольких доверенных устройствах (D5), Pairing Back-guard и шаги 1–2,
> ActionBar insets и доступность, строки сервиса в `strings.xml`, декомпозиция координатора и
> guard-тесты без Android-раннера (D12). Build Release — 0 warnings/0 errors, автотесты — все
> зелёные; device-проверки звонков/ducking/тревоги/DND/батареи/TalkBack/8h soak/100 циклов **не
> заявляются PASS** до реального прогона владельцем по чеклисту §F–§I.
> Предыдущий этап «Семейный продукт» (2026-12-16): кнопка «Понял» на экране Parent, подтверждение Stop,
> ночной KeepScreenOn, статус оптимизации батареи, пошаговые подсказки сопряжения, доступность
> live-region/TalkBack, edge-to-edge и светлая/тёмная навигационная панель, человекочитаемые
> ошибки диагностики, прогресс обновления в процентах; см. `docs/superpowers/specs/2026-12-16-family-product-design.md`.
> Store-этап (раздел 3 аудита: флейвор без auto-update, legal/URL/контакты, ассеты, Play-декларации)
> отложен владельцем на следующий этап.
> Huawei nova Y90 (Child) + Huawei nova 13 Pro (Parent), Android 12: сопряжение по QR, передача
> звука Child→Parent, MediaFlowing, **слышимость подтверждена владельцем**, screen-off, чистый Stop.
> v0.6.0: телефонный звонок на Parent или Child больше не рвёт media-сессию (playback/capture
> пересоздаются после звонка), громкий плач/крик приглушает музыку/аудиокнигу через
> `AUDIOFOCUS_GAIN_TRANSIENT_MAY_DUCK`, радионяня остаётся слышимой поверх плеера.
> v0.4.x: control heartbeat, ParentLossAlarm «Связь потеряна!» и telemetry; v0.4.7 T053 retest PASS:
> 10 s Wi-Fi flap → auto-recovery обеих MediaFlowing через 26 s (ещё 3 цикла 26/29/26 s), без ручного
> рестарта/crash; alarm снимается после восстановления. Ранее v0.4.4: live telemetry, alarm ≤5 s,
> terminal Failed + standalone high-importance alarm, screen-off 90 s. Остальная device-матрица
> (media-only alarm, звук/вибрация/DND, calls/BT/TalkBack device-прогон, 100 cycles/8h soak, OEM) — 007,
> не заявлена.
> Детали и ограничения —
> [docs/operations/device-test-results-2026-11-08.md](docs/operations/device-test-results-2026-11-08.md).
>
> **Не медицинское изделие.** Матрица включает Huawei/Android 12 и отдельные установки на
> Honor/Android 10 и Huawei MIS-LX9/Android 12, полная OEM-матрица не покрыта; device-сценарии
> «Семейного продукта — золотого стандарта» (звонки/audio focus, ducking и чувствительность,
> оффлайн-ИИ плача на реальном плаче, DND/full-screen тревога, ночной режим, Back-guard,
> Child-индикатор, TalkBack, APK-ассеты OnnxRuntime) и исправлений аудита 2026-12-22
> (уведомления/тревога/аудиофокус/обновления/строки), а также остаточная 007-матрица
> (Bluetooth/наушники, 8h soak, 100 reconnect-циклов, battery drain без зарядки, camera↔camera,
> media-only alarm, звук/вибрация/DND alarm-канала, OEM) — ожидают реального прогона владельца
> (Task 24 / 007); signing-chain/лицензия/privacy/публичная дистрибуция — **008** и только по
> решению владельца.

## Зачем

- **Child / Ребёнок**: работает микрофон, звук передаётся только в сторону родителя;
  локальное воспроизведение отсутствует.
- **Parent / Родитель**: работает динамик или выбранное устройство вывода; микрофон
  не запрашивается и не открывается.
- Основной сценарий работает в одной Wi-Fi LAN без интернета.
- Достоверная индикация состояния и восстановление связи важнее минимальной задержки.

Приложение **не является медицинским изделием**, не сертифицировано как средство
безопасности и не заменяет присмотр взрослого.

## Границы MVP

Входит: один APK для обеих ролей, явный выбор роли, обнаружение в текущей Wi-Fi сети,
безопасное сопряжение, односторонний audio-only Child → Parent, foreground service,
постоянное уведомление с действием «Остановить», автоматическое переподключение,
локальная тревога на Parent при потере связи, диагностика без записи аудио.

Входит также локальный оффлайн-детектор плача (YAMNet INT8 в APK, без сети и записи; DSP-fallback,
см. [docs/product/cry-model-card.md](docs/product/cry-model-card.md)) и настройки чувствительности Parent.
В v0.7.14: экран «Настройки» с разделом «Настройка батареи» («Работа в фоне», «Автозагрузка»,
«Косвенный запуск»), мастером настройки батареи при первом запуске после обучения и выбором
темы «Как в системе / Светлая / Тёмная»; новых разрешений нет, device-проверки ожидают
владельца (чеклист §P).

Не входит: видео, интернет/облачный relay, запись и хранение аудио, двусторонняя связь,
распознавание речи/облачный ML, несколько одновременных сессий, аккаунты, реклама, аналитические SDK.
Подробнее — [docs/product/vision.md](docs/product/vision.md).

## Документация

- [AGENTS.md](AGENTS.md) — процессные триггеры и ссылки на правила разработки.
- [MOBILE.md](MOBILE.md) — правила кода и проверок мобильного Android-проекта (включая quality gates §6).
- [AGENTS_baby_monitor.md](AGENTS_baby_monitor.md) — подробный гайд проекта.
- [CONTRIBUTING.md](CONTRIBUTING.md) — процесс PR, обязательные проверки и стиль.
- [SECURITY.md](SECURITY.md) — поддерживаемые версии и приватный канал раскрытия уязвимостей.
- [.specify/memory/constitution.md](.specify/memory/constitution.md) — проверяемые инженерные принципы.
- [docs/product/vision.md](docs/product/vision.md) — цели, пользователи, non-goals.
- [docs/product/roadmap.md](docs/product/roadmap.md) — фазы и статус milestone.
- [docs/product/cry-model-card.md](docs/product/cry-model-card.md) — оффлайн-модель детектора плача
  (источник, лицензия, SHA-256, ограничения, приватность).
- [docs/architecture/architecture.md](docs/architecture/architecture.md) — слои, зависимости, trust boundaries.
- [docs/architecture/adr/](docs/architecture/adr/) — журнал архитектурных решений.
- [.specify/specs/000-bootstrap/](.specify/specs/000-bootstrap/) — spec/plan/tasks текущей фазы.
- [CHANGELOG.md](CHANGELOG.md) — выпущенные пользовательские изменения.
- [docs/legal/privacy-policy-ru.md](docs/legal/privacy-policy-ru.md) — черновик политики
  конфиденциальности (аудио не записывается/не отправляется; нет аккаунтов/аналитики/рекламы).
- [docs/legal/terms-and-disclaimer-ru.md](docs/legal/terms-and-disclaimer-ru.md) — условия
  использования и дисклеймер (черновик для проверки владельцем).
- [docs/store/README.md](docs/store/README.md) — store-досье и owner-gated решения для публикации.
- [docs/store/listing-ru.md](docs/store/listing-ru.md) — черновик листинга.
- [docs/store/data-safety-ru.md](docs/store/data-safety-ru.md) — описание для Data Safety и FGS.
- [docs/store/assets-checklist.md](docs/store/assets-checklist.md) — чек-лист графических ассетов.
- [docs/operations/store-release-runbook.md](docs/operations/store-release-runbook.md) — пошаговая
  подготовка AAB (dry-run/signed artifacts) и ручная загрузка в магазин владельцем.
- [docs/operations/release-runbook.md](docs/operations/release-runbook.md) — ручной релиз, hotfix,
  rollback, incident и post-release smoke.
- [docs/security/pairing-threat-model.md](docs/security/pairing-threat-model.md) — threat model
  (сопряжение, signaling v2, обновления, локальный ИИ плача, special access, диагностика).
- [docs/operations/device-test-results-2026-12-17.md](docs/operations/device-test-results-2026-12-17.md) —
  последние device-результаты (одно устройство, 2026-12-17).
- `docs/superpowers/specs/2026-12-16-family-product-design.md` и
  `docs/superpowers/plans/2026-12-16-family-product.md` — «Семейный продукт» (2026-12-16).

## Требования к окружению

- .NET SDK — версия из [global.json](global.json) (10.0.400, feature band 10.0.4xx).
- Workload: `dotnet workload install android` (MAUI и другие workload не требуются).
- JDK 17 или новее; локальная проверка выполнена на JDK 21 (OpenJDK, поставляемый с Android SDK).
  CI использует Temurin 21 (см. `.github/workflows/ci.yml`).
- Android SDK: platform `android-36`, build-tools `36.0.0`, platform-tools. Обычно .NET Android
  находит SDK автоматически; если нет — задайте `ANDROID_HOME` (или `ANDROID_SDK_ROOT`).
- Для локальной проверки APK — Android-устройство или emulator.

Пример для Windows PowerShell (подставьте пути своего окружения; в репозиторий машинные пути
коммитить нельзя):

```powershell
$env:ANDROID_HOME = "<путь к Android SDK>"
$env:ANDROID_SDK_ROOT = $env:ANDROID_HOME
# JAVA_HOME обычно выставляется установщиком JDK; при необходимости:
# $env:JAVA_HOME = "<путь к JDK 17+>"
```

## Сборка и тесты

Обязательные quality gates (см. [MOBILE.md](MOBILE.md) §6):

```powershell
dotnet restore BabyMonitor.slnx
dotnet build BabyMonitor.slnx --no-restore -c Release
dotnet test BabyMonitor.slnx --no-build -c Release
dotnet format BabyMonitor.slnx --verify-no-changes --no-restore
dotnet list BabyMonitor.slnx package --vulnerable --include-transitive
```

> Lock-файлы NuGet (`packages.lock.json`) сейчас **не включены**: эксперимент с генерацией под
> SDK 11.0.101 откатан, чтобы не рисковать NU1004 в CI с SDK 10.0.400 из `global.json`. Включение
> требует перегенерации lock-файлов под CI SDK 10.0.400 — решение владельца.

Точечный запуск тестов:

```powershell
dotnet test tests/BabyMonitor.Domain.Tests/BabyMonitor.Domain.Tests.csproj -c Release
dotnet test tests/BabyMonitor.Application.Tests/BabyMonitor.Application.Tests.csproj -c Release
dotnet test tests/BabyMonitor.Architecture.Tests/BabyMonitor.Architecture.Tests.csproj -c Release
dotnet test tests/BabyMonitor.Infrastructure.Tests/BabyMonitor.Infrastructure.Tests.csproj -c Release
```

Debug APK (только для локального smoke-теста, не для распространения; собирается self-contained,
чтобы устанавливаться и запускаться на устройстве, а не зависеть от fast deployment):

```powershell
dotnet publish src/BabyMonitor.App/BabyMonitor.App.csproj -c Debug -f net10.0-android -p:AndroidPackageFormat=apk -p:EmbedAssembliesIntoApk=true -o artifacts/debug-apk
# APK: artifacts/debug-apk/io.github.dzirt089.babymonitor-Signed.apk
```

## CI

[.github/workflows/ci.yml](.github/workflows/ci.yml) запускается на `pull_request`,
`push` в `main` и вручную (`workflow_dispatch`). CI выполняет restore, build, format,
vulnerability scan, repository hygiene, все тестовые проекты (включая
architecture tests), собирает покрытие с порогом line coverage 60% (Domain/Application/
Infrastructure) и собирает debug APK, который публикуется только как artifact (хранение
14 дней), но не как GitHub Release.

Скачать APK: открыть нужный run в GitHub Actions → блок `Artifacts` → `debug-apk`
(файл `io.github.dzirt089.babymonitor-Signed.apk`; это self-contained debug-сборка для локального smoke).

## Release

Релиз собирается [.github/workflows/release.yml](.github/workflows/release.yml) только по
SemVer-тегу `vMAJOR.MINOR.PATCH`. Тег создаёт владелец или делегированный агент для тестовых
сборок v0.x (см. [release-runbook](docs/operations/release-runbook.md)); теги не двигаются. Workflow:

1. проверяет формат тега, совпадение `vX.Y.Z` с `Directory.Build.props`
   (`BabyMonitorVersionMajor/Minor/Patch`), нахождение коммита тега в истории `main`,
   наличие раздела версии в `CHANGELOG.md`;
2. заново выполняет restore, build, format, vuln scan, все тестовые проекты,
   coverage gate 60% и architecture tests;
3. собирает release APK и подписывает его **только** при наличии signing secrets
   в GitHub Environment `release`; проверяет `zipalign -c -P 16`, 16 KB ELF-выравнивание
   `.so`, метаданные и SHA-256 сертификата подписи;
4. для store AAB выполняет `jarsigner`, `bundletool validate` и `bundletool dump manifest`
   (package/versionCode/versionName из самого AAB), ELF-проверку и `sha256sum`;
5. считает SHA-256 APK, создаёт GitHub Release (идемпотентно: при существующем релизе
   обновляет ассеты/заметки; тело релиза — секция `CHANGELOG.md` для версии, fallback —
   `--generate-notes`) и прикладывает APK, checksum и `update-manifest.json`;
6. никогда не создаёт и не двигает теги; AAB в GitHub Release не прикладывается.

Если secrets не настроены, release job завершается понятной ошибкой до публикации;
диагностический dry-run (без production-подписи) доступен только ручным запуском workflow,
его артефакт не предназначен для установки как релиз.

**Подготовка AAB (без публикации в GitHub Release).** Кроме APK workflow собирает Android App
Bundle как artifact (не вложение GitHub Release, side-load APK и `update-manifest.json` не
меняются):

- `release-dry-run-aab` — diagnostic unsigned AAB (только `workflow_dispatch`, 7 дней);
- `store-aab` — signed store AAB из release job (push тега, Environment `release`, 14 дней,
  с `app-release.aab.sha256`).

Публикация AAB в выбранный магазин (Google Play/RuStore), Play App Signing и Data Safety —
**owner-gated** (решает и выполняет владелец вручную; см.
[store-release-runbook](docs/operations/store-release-runbook.md)).

> **ApplicationId:** `io.github.dzirt089.babymonitor` — утверждён в [ADR-0010](docs/architecture/adr/0010-final-application-id.md)
> до первого тега. После публикации смена id означает другое приложение и ломает цепочку обновлений.
> Если id когда-либо изменится — нужен новый ADR, обновление `TargetFrameworkTests` и README;
> release workflow читает ApplicationId из csproj через `dotnet msbuild -getProperty:ApplicationId`.

`v0.2.0` — первая тестовая сборка для device-проверок (pairing UI); передача звука реализована в
`v0.3.0`/`v0.3.1` и подтверждена владельцем на двух реальных устройствах (2026-11-08). Постоянный
keystore и Environment `release` с signing secrets подготовлены. Репозиторий публичный (решение
владельца); на публичном GitHub Free доступны repository rulesets/branch protection, required
reviewers для environments и secret scanning/push protection — их фактическое включение остаётся
на усмотрение владельца (см. [release-runbook](docs/operations/release-runbook.md)). Подробности
версионирования — [docs/architecture/adr/0009-android-versioning.md](docs/architecture/adr/0009-android-versioning.md).

## Тестовые сборки (side-load)

До публичного распространения тестовые сборки выкладываются как **GitHub Releases** (репозиторий
публичный по решению владельца) и устанавливаются на устройства вручную; начиная с v0.5.0 работает
встроенная проверка обновлений ([ADR-0012](docs/architecture/adr/0012-app-auto-update.md),
[spec 009](.specify/specs/009-app-auto-update/spec.md)), ручная/автоматическая (раз в сутки, по любой
сети — Wi-Fi или мобильной, отключаемо) с проверкой SHA-256/подписи и установкой через PackageInstaller:

1. GitHub → Releases → нужная версия → скачать `io.github.dzirt089.babymonitor-Signed.apk` и
   `app-release.apk.sha256`.
2. Проверить SHA-256 APK и сверить с checksum.
3. Установить на устройства (разрешить установку из неизвестных источников). Обновления ставятся
   «поверх»: подпись постоянным release keystore не меняется.
4. Чек-лист проверок для текущей сборки — в [docs/operations/](docs/operations/).

> **Signaling v2 (v0.7.7, breaking):** обновлены кадры `Settings`/`SettingsAck`/`CryState`/
> `CryStateAck` и `CurrentVersion = 2`; старые APK отклоняются на handshake (`UnsupportedVersion`).
> Обновлять оба устройства (Child и Parent) вместе.

Тестовая сборка не является медицинским изделием: передача звука подтверждена
владельцем на v0.3.1 (Huawei pair, Android 12); семейные UX/инженерные изменения 2026-12-16,
исправления «Семейного продукта — золотого стандарта» 2026-12-17, аудита 2026-12-22 и v0.7.8
требуют отдельной device-проверки по чеклисту §F–§L (см.
[docs/operations/device-test-checklist-v0.3.0.md](docs/operations/device-test-checklist-v0.3.0.md)).
Device-пункты не заявляются PASS до реального прогона владельцем.
Последние device-результаты (одно устройство Huawei MIS-LX9, 2026-12-17) —
[docs/operations/device-test-results-2026-12-17.md](docs/operations/device-test-results-2026-12-17.md);
более ранние парные результаты (2026-11-08) —
[docs/operations/device-test-results-2026-11-08.md](docs/operations/device-test-results-2026-11-08.md).
Открытые ограничения (media-only alarm, sound/vibration/DND, calls/BT/TalkBack, soak/100
cycles/OEM) остаются до реального прогона.
Полная release readiness matrix (AGENTS §16) не пройдена; Store-этап отложен до следующего решения.

## Подпись и секреты

Keystore, пароли и signing secrets **запрещено** хранить в репозитории, истории Git,
логах и артефактах. Ожидаемые имена secrets (значения задаёт владелец репозитория
вручную в GitHub Environment `release`):

- `ANDROID_KEYSTORE_BASE64`
- `ANDROID_KEY_ALIAS`
- `ANDROID_KEY_PASSWORD`
- `ANDROID_KEYSTORE_PASSWORD`

## Third-party licenses

Проект использует сторонние компоненты; лицензии и уведомления — в
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

Media-библиотека **SIPSorcery** принята владельцем в [ADR-0005](docs/architecture/adr/0005-media-transport-library.md):
BSD-3-Clause + Additional Use Restriction; версия зафиксирована `10.0.17` в `Directory.Packages.props`.
Пакет подключён к Infrastructure и используется media/signaling-адаптером
(005 phase 2; [ADR-0007](docs/architecture/adr/0007-local-security-signaling-pairing.md) Accepted).
Шрифт **Manrope** распространяется по SIL OFL 1.1 (см. `THIRD-PARTY-NOTICES.md` и
`src/BabyMonitor.App/Resources/raw/manrope_ofl.txt`).

## Лицензия

MIT — см. [LICENSE](LICENSE).
