Сценарий: 02 — задача с нуля

# Задача с нуля: «Семейный продукт» — доведение радионяни для семьи перед Store

**Сценарий:** 02 — задача с нуля

---

## Ядро v1

**Цель:** реализовать семейные инженерные и UI/UX улучшения из аудита
`D:\Harness\Work-1\store-readiness-audit-2026-12-16.md` (разделы 1–2) по спеке
`docs/superpowers/specs/2026-12-16-family-product-design.md` и плану
`docs/superpowers/plans/2026-12-16-family-product.md`; Store-этап (раздел 3 аудита) выполнить
отдельно следующим.

**Что нельзя:**
- не менять: media transport/протокол signaling, pairing-криптографию, роли Child/Parent,
  ApplicationId/versionCode/подпись, `global.json`, signing secrets, owner-gated статусы Store;
- не добавлять NuGet-пакеты; не переносить Android-типы в Domain/Application;
- не логировать/сохранять PCM/Opus, токены, ключи, полные fingerprints, IP, персональные данные;
- не ослаблять существующие тесты; Store-документы и Store-блокеры не закрывать фиктивно;
- не объявлять device-сценарии выполненными без реального прогона;
- отложенные решения (крупный рефакторинг координатора, ReconnectPolicy MaxAttempts, аудио-источник,
  адаптивный Opus, выбор нескольких peer, Child-индикатор, ru-only) не менять молча — фиксировать
  в `DECISIONS.md`.

**Прогресс:**
- 2026-12-16 — созданы спека, план и активная задача; старт реализации «Семейного продукта».
- 2026-12-16 — инженерные правки §2.1 и UI/UX §2.2 реализованы (NSD, QR throttle, audio
  capture/playback, connectivity, disposed guard, cleanup observer, APK cleanup, ack на экране,
  Stop-диалог, accessibility, тексты, pairing, KeepScreenOn/ночь, батарея, WindowInsets,
  `windowLightNavigationBar`, прогресс %, `roundIcon`).
- 2026-12-16 — независимое ревью пройдено; замечания закрыты: ack через привязку/binder вместо
  `StartService`, локальный ack-снимок с guard, bounded NSD Stop без возврата без Stopped,
  `NsdServiceInfo` dispose, `LastError`, Connectivity под `_gate`, один IME-отступ на API 30+,
  Stop-диалог без `async void`, статус батареи при пустом `PackageName`, обязательный
  `installNotCompletedMessage`, частичное освобождение ресурсов в `MediaSessionFactory`.
- 2026-12-16 — обновлены CHANGELOG/DECISIONS/README/roadmap/vision/device-checklist §G и внешний
  файл аудита (§7); Store-этап явно отложен.
- 2026-12-16 — финальное независимое ревью diff: blocker/high закрыты (binder-ack больше не
  вызывает `StopSelf` на привязанном сервисе без foreground-сессии; освобождение оставшихся
  `NsdServiceInfo` при остановке/ранних выходах); прогон после правок: build 0/0, тесты 836/836,
  format exit 0, vuln чисто, `git diff --check` чист.
- 2026-12-17 — «Семейный продукт — золотой стандарт»: задачи 1–22 реализованы и прошли независимое
  ревью (коммиты `d0e3602..87ec434`): ночная надёжность D1/D2/D3, RMS/пресеты/авто-калибровка
  D4/D13, оффлайн-ИИ плача D14 (YAMNet INT8, OnnxRuntime 1.22.1), Opus FEC/телеметрия F16/F42,
  DND/full-screen D6, возврат в сессию, Pairing Back-guard/шаги, ночной режим/Child-индикатор/
  проверка звука, ActionBar insets/доступность, строки сервиса в `strings.xml`, декомпозиция
  координатора, guard-тесты и CI-порог покрытия 60 %.
- 2026-12-20 — device-прогон v0.7.1 на двух устройствах (Huawei BTK-W09 Parent + Huawei CTR-LX1
  Child, Android 12/API 31): сопряжение по QR (paste-путь, code 871510), мониторинг и звук
  (level/пакеты/диагностика), Stop/повторный старт, обрыв Wi-Fi → D1 reconnect + тревога/«Понял»,
  экран выключен 30 с, права (Parent без RECORD_AUDIO), ночной режим/чекбоксы; найден и исправлен
  дефект — устаревший `AudioLevelPercent` в `Reconnecting` (сброс в 0, +1 тест, 1020/1020).
  Первый старт Parent после долгой паузы один раз упал `PeerUnavailable` (stale mDNS candidate,
  T007a bounded 250 мс), повторный старт успешен — наблюдение без изменения контракта.
- 2026-12-20 — device-проверка ducking (v0.7.1, Parent BTK-W09 с Bookmate, Child CTR-LX1): на
  громком звуке рядом с Child (владелец) при выключенных «Распознавать плач (ИИ)» и «Подстраиваться
  под фоновый шум» радионяня запросила AUDIOFOCUS_GAIN_TRANSIENT_MAY_DUCK (granted), система
  приглушила Bookmate (`duckPlayers winner=10311 loser=10170`, `ducking player piid:6671`), после
  стихания фокус отпущен и Bookmate восстановлен (`unduckUid 10170`, `unducking piid:6671`); тихий
  тон (amp 0.02) attention не вызвал; с включённым по умолчанию ИИ плача attention гейтится
  `IsCryConfirmed` — тон 1000 Гц (пик ~69%) attention не включает; настройки возвращены как были.
  С холодным телом не проверялись: звонки, Bluetooth/наушники, ИИ на реальном плаче.
- 2026-12-20 — наблюдаемость ИИ плача (2026-12-20-cry-ai-diagnostics, одобрено): в снимок
  `MediaSessionSnapshot` (Parent) и «Диагностику» добавлены «ИИ плача: активен|окно не набрано|
  недоступен (DSP-fallback)|выключен», «Вероятность плача: 0.xx», «Плач подтверждён: да/нет»
  (модель `CryAiDiagnostics`, публикация в координаторе, экран/отчёт); +24 теста, всего 1044/1044,
  build Release 0/0, format/чистый vuln/diff. APK `bm-apk3` (SHA-256 `be586a23…`) установлен на
  Parent; device-проверка «Диагностики» приостановлена: планшет Parent на экране блокировки PIN.
- 2026-12-20 — выпущен v0.7.2 (main `f748908`, tag `v0.7.2`, CI+Release success, GitHub Release с
  APK/checksum/manifest); на Parent установлен релизный APK 0.7.2 (подпись совпала, установка
  поверх прошла). Найден и исправлен дефект «Скачать и установить» на экране «Обновления»:
  `UpdateActivity` вызывал `GetString(update_progress_percent_format, downloadPercent)` с
  Java-форматом → `UnknownFormatConversionException` (падение при первом кадре загрузки);
  заменено на `string.Format(..., GetString(id), downloadPercent)`, +guard-тест
  `AndroidFormatStringUsageTests`, версия поднята до 0.7.3. Выпущен v0.7.3 (main `7dcdd5b`, tag
  `v0.7.3`, Release run 50660866702 success, APK SHA-256 `c2315033…bf4ca`). Установлен на два
  телефона: Child CTR-LX1 (`WKUYD22914002755`, было 0.7.1) и Honor YAL-L21 Android 10
  (`BQL0220312001474`, было 0.5.0, versionCode 500, сертификат совпал `7704f4de…`) — оба 0.7.3
  (703), запускаются без падений; на Honor экран «Обновления» → «Проверить обновления» → «У вас
  последняя версия». Планшет Parent BTK-W09 (`GYGYD23C25207390`, подключён 2026-12-21): 0.7.2 →
  **0.7.3 (703)**, подпись `c82866da` та же, запуск без падений, «Обновления» → «Проверить
  обновления» → «У вас последняя версия». Все три устройства на 0.7.3.
- 2026-12-21 — установлен v0.7.3 на два Huawei MIS-LX9 (Android 12/API 31): `4CZ9K25529002245`
  (было 0.5.0 → 0.7.3 через `adb install -r`, подпись `c82866da` совпала, запуск без падений) и
  `4CZ9K25529002279` (было 0.6.0, отладочная подпись `CN=Android Debug`
  `e38b8f5a…b202` → `INSTALL_FAILED_UPDATE_INCOMPATIBLE`; по согласованию владельца 0.6.0 удалена,
  поставлена 0.7.3, данные очищены — требуется повторное сопряжение; «Обновления» → «Проверить
  обновления» → «У вас последняя версия», падений нет).
- 2026-12-17 — Task 23 (F43): README (честный статус без device-PASS), CHANGELOG `[Unreleased]`,
  DECISIONS (сводка D1–D14), roadmap/vision, device-checklist §I, внешний `family-product-audit-2026-12-16.md`
  (статусы F01–F43: 37 исправлено кодом/тестом/документацией, 6 device-only ожидают владельца),
  TASK.md; заодно исправлены тривиальные FINALNEWLINE и порядок using по `dotnet format`.

**Открытые вопросы:** Store-этап отложен по решению владельца; device-проверки новых функций —
на другой машине владельца и фиксируются в чеклисте без статуса PASS (F06, F10, F36–F40 и замеры
F09/F42/D13/D14 — Task 24).

---

## Одобрение

`Одобрение плана: 2026-12-16, владелец: «давай разделим, сейчас реализуем и фиксируем везде реализацию "Семейный продукт", а затем уже стор» — спека и план 2026-12-16-family-product одобрены.`
`Одобрение плана: 2026-12-16, владелец: «приступай к реализации» — спека docs/superpowers/specs/2026-12-16-family-product-gold-audit.md и план docs/superpowers/plans/2026-12-16-family-product-gold.md одобрены (включая оффлайн-нейродетектор плача на телефоне, D14).`
`Одобрение плана: 2026-12-20, владелец: «Да» — спека docs/superpowers/specs/2026-12-20-cry-ai-diagnostics.md и план docs/superpowers/plans/2026-12-20-cry-ai-diagnostics.md одобрены.`
`Одобрение плана: 2026-12-20, владелец: «На двух устройствах проверить работоспособность программы радионяня, устраняя найденные проблемы. Протестировать все тщательно.» — спека docs/superpowers/specs/2026-12-20-stale-audio-level-on-reconnect.md и план docs/superpowers/plans/2026-12-20-stale-audio-level-on-reconnect.md одобрены.`
`Одобрение плана: 2026-12-20, владелец: «не смог обновить версию, нажал скачать и установить — вылетела ошибка!»; «на телефоне проверь, на планшете новая версия уже стоит»; «и установи на другом телефоне новую версию, там 0,5,0 стоит и не хочет обновляться» — спека docs/superpowers/specs/2026-12-20-update-progress-format-crash.md и план docs/superpowers/plans/2026-12-20-update-progress-format-crash.md одобрены.`

## Спека

`docs/superpowers/specs/2026-12-16-family-product-design.md`

## План

`docs/superpowers/plans/2026-12-16-family-product.md`

## Критерии готовности

- [x] Инженерные пункты §2.1 спеки реализованы (NSD, QR throttle, audio capture/playback, connectivity,
  host disposed guard, cleanup observer, APK cleanup, строки App) с тестами или platform-only фиксацией.
- [x] UI/UX пункты §2.2 спеки реализованы (ack на экране, подтверждение Stop, accessibility, тексты,
  pairing подсказки, KeepScreenOn/ночь, статус батареи, WindowInsets/windowLightNavigationBar,
  прогресс %, roundIcon) с тестами/guard-тестами.
- [x] Build Release 0 warnings/0 errors; все тесты зелёные; format на копии без `global.json` exit 0;
  vuln scan чист; `git diff --check` чист.
- [x] Обновлены CHANGELOG/DECISIONS/TASK/README/roadmap/vision/device-checklist и внешний файл аудита;
  Store-этап явно отложен.
- [x] Независимое ревью субагентом пройдено; коммит и push в `feature/gold-standard` выполнены.

## Итог

- **Сделано:** «Семейный продукт» (2026-12-16) и «Семейный продукт — золотой стандарт» (2026-12-17,
  43 находки аудита, задачи 1–23) реализованы в ветке `feature/gold-standard`; Store-этап (раздел 3
  аудита) отложен владельцем; замечания независимых ревью закрыты. F01–F43 трассированы: 37
  закрыты кодом/тестами/документацией, 6 (F06, F10, F36, F37, F39, F40) — device-only и ожидают
  владельца; дополнительные device-замеры — §I чеклиста.
- **Чем проверено (2026-12-17):** build Release 0 warnings/0 errors; `dotnet test BabyMonitor.slnx
  --no-build -c Release` — Domain 48, Architecture 142, Infrastructure 244, Application 584, всего
  **1018/1018**; `dotnet format --verify-no-changes --no-restore` на копии без `global.json` —
  exit 0 (исправлены 9 FINALNEWLINE и порядок using в `QrCameraScanner.cs`);
  `dotnet list ... package --vulnerable --include-transitive` — уязвимых пакетов нет
  (exit 0); `git diff --check` — чисто. **Device-прогон новых функций не выполнялся и не
  заявляется PASS**: звонки/ducking/ИИ плача/DND/full-screen/ночной режим/Back-guard/Child-индикатор/
  TalkBack/100 циклов/8h soak/battery/OnnxRuntime-в-APK — по чеклисту §F–§I владельцем (Task 24).
  Ранее (2026-12-16): 836/836 тестов.
- **Проверить руками сверх критериев:** device-чеклист `docs/operations/device-test-checklist-v0.3.0.md`
  §F–§I (звонки, ducking, ИИ, DND, UI, батарея, soak, 100 циклов).

---

## Аудит v0.7.3 (2026-12-22)

`Одобрение плана: 2026-12-22, владелец: «Приступай к исправлению всех доказанных проблем… Работай пуллом агентов, с обязательной проверкой после TDD и после исправления всех — провести ДРУГИМ независимым агентом аудит проекта» — спека docs/superpowers/specs/2026-12-22-audit-fixes-design.md и план docs/superpowers/plans/2026-12-22-audit-fixes.md одобрены.`

Неподтверждённые/device-only пункты: `docs/operations/audit-2026-12-22-unproven-and-decisions.md`.

- 2026-12-22 — волна RED/GREEN по одобренному плану: тесты зон A–E сначала падали по ожидаемым
  причинам, затем production/CI исправлены; все доказанные пункты отчёта закрыты (media/realtime,
  updates/release/CI, audio, Android service/UI, строки/guard-тесты/документация). Итог:
  build Release 0 warnings/0 errors, `dotnet test` — Domain 48, Architecture 215, Infrastructure 266,
  Application 639, всего **1168/1168**; `git diff --check` чист. Независимое ревью зон A–E выявило
  замечания (гонки/ложнозелёные guard-тесты/остаточные дефекты); они закрыты после повторной
  RED/GREEN-волны и повторного полного прогона. Финальный независимый аудит другим агентом выполнен:
  Critical/High не найдено, 2 Medium + 4 Low.

## Цикл 2 по находкам независимого аудита (2026-12-22)

`Одобрение плана: 2026-12-22, владелец: «Полностью одобряю. Запускай цепочку исправлений также, и с пулом субагентов» — спека docs/superpowers/specs/2026-12-22-independent-audit-followup-design.md и план docs/superpowers/plans/2026-12-22-independent-audit-followup.md одобрены.`

- 2026-12-22 — цикл 2 (RED/GREEN с пулом агентов): тесты по пунктам 1–6 сначала падали, затем
  минимальные исправления внесены; после независимого ревью закрыты остаточные гонки публикации
  координатора (сериализованный SnapshotDispatcher и сверка актуальности перед каждым подписчиком),
  гонка Clear/новая запись статуса установки, бесконечный цикл QR-ошибки, флейка тестов и лимит
  строк Publishing.cs. Итог: build Release 0 warnings/0 errors, `dotnet test` — Domain 48,
  Architecture 234, Infrastructure 266, Application 645, всего **1193/1193**; уязвимых пакетов нет;
  `git diff --check` — без ошибок и без CRLF-warning. Независимая финальная проверка цикла 2:
  блокеров и новых Critical/High/Medium нет; Low-остатки (историческая запись 1019→1018,
  узкое окно проверка→вызов подписчика задокументировано в XML-контракте SnapshotChanged).

## Релиз v0.7.4 (2026-12-22)

`Одобрение плана: 2026-12-22, владелец: «Закомить и запуш изменения с выпуском новой версии. Проследи CI/CD чтобы успешно прошло, при ошибках — исправляй» — спека docs/superpowers/specs/2026-12-22-release-0.7.4-design.md и план docs/superpowers/plans/2026-12-22-release-0.7.4.md одобрены.`

- 2026-12-22 — версия поднята до 0.7.4 (versionCode 704), CHANGELOG/README/roadmap обновлены;
  GitHub Actions repository variable `RELEASE_SIGNING_CERT_SHA256` установлена (публичный SHA-256
  release-сертификата, сверенный с подписанным APK v0.7.3). Локальные проверки после bump:
  build Release 0 warnings/0 errors, тесты 1193/1193, уязвимых пакетов нет, `git diff --check` чист;
  `dotnet format --verify-no-changes --no-restore` на временной копии без `global.json` — exit 0.

## Релиз v0.7.5 (2026-12-22)

`Одобрение: то же указание владельца «Проследи CI/CD чтобы успешно прошло, при ошибках — исправляй» — спека docs/superpowers/specs/2026-12-22-release-apksigner-format-fix-design.md и план docs/superpowers/plans/2026-12-22-release-apksigner-format-fix.md.`

- 2026-12-22 — Release run 51041403591 по тегу v0.7.4: verify-джоб и сборка подписанного APK
  успешны, release job упал на шаге «Verify APK metadata and signing certificate»:
  `Expected exactly one APK signer, found 0` из-за нового формата вывода `apksigner`
  (`V3.0 Signer: certificate ...`) в build-tools 37; GitHub Release не создан. Тег v0.7.4 не
  перемещался; RED/GREEN architecture-тест на оба формата, разбор в workflow исправлен.
  Версия поднята до 0.7.5 (versionCode 705); после локальных проверок — commit/push, зелёный CI,
  тег v0.7.5 и Release workflow.

## Дизайн «Тихая ночь» и обучение (2026-12-22)

`Одобрение плана: 2026-12-22, владелец: «Только давай текст спрячем под знак вопроса и сделаем обучение. Видеть постоянно стену текста не желаю. Достаточно один раз при первом запуске, потом по кнопке "Обучение". Глянь Figma, он подключен. Если не заработает - без нее»; «Ты же это тоже сделаешь?» (направление Calm Night и список экранов) — спека docs/superpowers/specs/2026-12-22-calm-night-tutorial-design.md и план docs/superpowers/plans/2026-12-22-calm-night-tutorial.md.`

- 2026-12-22 — Figma MCP проверен: `plugin not connected`; по решению владельца работаем без Figma.
  Требования: Calm Night (светлая/ночная палитра, Manrope/крупная типографика, воздух, радиусы
  20–24), главный экран без постоянной стены текста, знак вопроса и кнопка «Обучение», обучение
  один раз при первом запуске и по кнопке; переработать сопряжение, мониторинг, диагностику,
  обновления и доверенные устройства.

- 2026-12-22 — реализовано: палитра Calm Night (светлая/ночная), Manrope для API 26+ (fallback
  sans-serif для API 24–25), главный экран без постоянной стены текста с кнопками «?» и
  «Обучение», 4-шаговый TutorialActivity с флагом `tutorial_seen` в `babymonitor_ui` (первый
  запуск + повторный вызов), stepper сопряжения, hero-карточка мониторинга и кнопка «Понял»,
  кольцо уровня звука Child, карточный список доверенных устройств и прогресс обновлений.
  Обновлены/добавлены guard-тесты (`CalmNightDesignTests`, `ScreenRedesignTests`,
  `ThemeResourcesTests`). Итог: build Release 0 warnings/0 errors; тесты — Domain 48, Architecture
  239, Infrastructure 266, Application 645, всего **1198/1198**; format-check на копии без
  `global.json` — exit 0; уязвимых пакетов нет; `git diff --check` чист. Figma MCP остался
  `plugin not connected` — работали без Figma. Проверка на устройстве/эмуляторе не выполнялась;
  коммит/пуш не выполнялись (в запросе не просили).

## Релиз v0.7.6 (2026-12-22)

`Одобрение плана: 2026-12-22, владелец: «Закоммить и запушь эти изменения, выпусти новый релиз и проследи чтобы он выпустился» — спека docs/superpowers/specs/2026-12-22-release-0.7.6-design.md и план docs/superpowers/plans/2026-12-22-release-0.7.6.md одобрены.`

- 2026-12-22 — релиз 0.7.6 (versionCode 706): в CHANGELOG перенесены дизайн Calm Night и обучение,
  версия поднята в Directory.Build.props, README/roadmap обновлены; дополнительно в 0.7.6 включены
  обновления по мобильной сети (Wi-Fi-only gate удалён). Далее локальные проверки, коммит/пуш,
  зелёный CI, тег v0.7.6 и контроль Release workflow.

## Обновления по мобильной сети (2026-12-22)

`Одобрение плана: 2026-12-22, владелец: «Добавь скачивание обновлений и по мобильной сети, а то требует только Wi-Fi» — спека docs/superpowers/specs/2026-12-22-updates-mobile-network-design.md и план docs/superpowers/plans/2026-12-22-updates-mobile-network.md одобрены.`

- 2026-12-22 — Wi-Fi-only gate проверки и скачивания обновлений заменён на любую сеть
  (Wi-Fi/Ethernet/мобильная); при отсутствии интернета ошибка приходит из HTTP-слоя как
  `updates.network`. Удалены зависимость `AppUpdateCoordinator` от `IConnectivityMonitor` и код
  `AppUpdateErrorCodes.NoWifi`; обновлены `UpdateComposition`, строки `update_auto_check` /
  `update_network_note`, `AppUpdateCoordinatorTests` (RED→GREEN), ADR-0012, spec/plan/tasks 009,
  README и roadmap. Локально: build Release 0 warnings/0 errors, тесты 1198/1198, format-check на
  копии без `global.json` — exit 0, уязвимых пакетов нет, `git diff --check` чист; фикс входит в
  релиз 0.7.6.

## Настройки Parent не работают: доставка на Child (2026-12-22)

`Одобрение плана: 2026-12-22, владелец: «Прими ответы и приступай. Решай пулом субагентов по mcp superpowers. В конце коммит, пуш, новая версия - убедись что все CI\CD прошли без ошибок, иначе исправляй.» — ответы: чувствительность на Child = цифровое усиление PCM по 5 пресетам; фоновый шум на Child = адаптивный шумовой гейт; ИИ плача = классификатор на Parent + дублирование на Child, обмен настройками/ответами в обе стороны; signaling-протокол до v2; формулу авто-калибровки менять; индикацию attention/плача в UI Parent добавить (визуально красиво). Спека docs/superpowers/specs/2026-12-22-parent-settings-child-delivery-design.md и план docs/superpowers/plans/2026-12-22-parent-settings-child-delivery.md одобрены.`

**Цель:** выяснить и исправить, почему настройки Parent «чувствительность микрофона»,
«подстраиваться под фоновый шум» и «распознавать плач (ИИ)» не дают эффекта с момента первого
внедрения; по указанию владельца проверена и подтверждена гипотеза о доставке настроек с Parent
на Child.

**Что нельзя:**
- не менять: pairing-криптографию, роли Child/Parent, ApplicationId/versionCode/подпись,
  signing secrets;
- не добавлять NuGet-пакеты; не переносить Android-типы в Domain/Application;
- не логировать/сохранять PCM/Opus, токены, ключи, полные fingerprints, IP, персональные данные;
- не ослаблять существующие тесты; без одобрения не менять формулу D13/D14 и протокол signaling;
- не объявлять device-сценарии выполненными без реального прогона.

**Прогресс:**
- 2026-12-22 — `git pull --ff-only origin main` (7a4569b → 0b274f8, v0.7.6 + фикс обновлений по
  мобильной сети). Разведка: 8 субагентов в двух веерах (UI/путь настроек, аудио-конвейер,
  регрессия v0.7.1..HEAD, тесты/контракты, audio focus/ducking, ONNX/Release/AOT, жизненный цикл
  UI/SharedPreferences, история/документация). Подтверждено: проводка Parent-настроек локальна
  (UI → `AudioDetectionSettingsStore` → Parent-цикл → `AudioLevelDetector`/`CryDetector` →
  `attention` → ducking чужих плееров); доставки настроек на Child нет вообще (в signaling нет
  сообщения настроек, Child-цикл использует `new AudioLevelDetector()` с дефолтами, захват без
  усиления/обработки, классификатор только на Parent). Дополнительные причины: авто-калибровка
  по умолчанию маскирует пресеты, гейт ИИ по умолчанию сужает attention, состояние видно только
  в «Диагностике». Созданы спека и план, код не менялся — ждём одобрения.

**Прогресс (продолжение):**
- 2026-12-22 — владелец одобрил план и ответил на вопросы (усиление PCM по 5 пресетам; адаптивный
  шумовой гейт; ИИ плача на Parent + дублирование на Child; обмен с ответами в обе стороны;
  signaling v2; новая формула авто-калибровки; бейдж состояния Parent). Реализация пулом
  субагентов по TDD: RED-тесты (Application/Infrastructure/Architecture guards) → GREEN
  Application+Infrastructure (730/322) → GREEN UI/App → исправление двух guard-падений
  (`ChildRuntimeSettings` вынесен в отдельный файл; `MediaLoops.cs`/`Publishing.cs` разгружены
  partial-файлами `MonitoringMediaCoordinator.Control.cs` и `.ControlPublishing.cs`).
- 2026-12-22 — независимое ревью (2 агента): исправлены гонка ранних control-событий (повтор
  `Settings` до `SettingsAck`, периодический повтор `CryState`, интервал 1 с), потолок гейта
  −30 dBFS и быстрое снижение оценки фона (0.25) в `ChildAudioProcessor`, `SetAttentionActive`
  инкрементит `_controlStateVersion`, порядок публикации attention; добавлены регрессионные тесты.
- 2026-12-22 — проверки: Release-сборка на ASCII-копии (как CI) — 0 warnings/0 errors; тесты —
  Domain 48, Application 733, Infrastructure 322, Architecture 247, всего **1350/1350**;
  `dotnet format --verify-no-changes --no-restore` на копии без `global.json` — exit 0;
  `dotnet list package --vulnerable --include-transitive` — уязвимых нет; `git diff --check` чист.
  Version 0.7.7 (707), CHANGELOG/DECISIONS/README/roadmap/device-checklist обновлены.
  Device-проверки (доставка, усиление/гейт, ИИ на реальном плаче, бейдж) не выполнялись —
  ждут владельца (§F–§J).

## Спека (задача 2026-12-22)

`docs/superpowers/specs/2026-12-22-parent-settings-child-delivery-design.md`

## План (задача 2026-12-22)

`docs/superpowers/plans/2026-12-22-parent-settings-child-delivery.md`

## Настройки Parent не работают после v0.7.7: доставка, гейт передачи по плачу, шумоподавитель, индикация Child (2026-12-23)

`Одобрение плана: 2026-12-23, владелец: «Одобряю — приступай» — спека docs/superpowers/specs/2026-12-23-parent-settings-delivery-fix-design.md и план docs/superpowers/plans/2026-12-23-parent-settings-delivery-fix.md одобрены.`

**Цель:** найти вероятные причины, почему настройки Parent («чувствительность микрофона»,
«подстраиваться под фоновый шум», «распознавать плач (ИИ)») не действуют после v0.7.7, и
исправить: надёжная доставка и применение настроек, гейт передачи звука Child по
подтверждённому плачу (микрофон слушает всегда), реальный шумовой подавитель, строка индикации
ИИ плача и принятых настроек на Child.

**Что нельзя:**
- не менять: протокол signaling v2 (текущих типов/кодека достаточно), pairing-криптографию,
  роли Child/Parent, ApplicationId/versionCode/подпись, signing secrets;
- не добавлять NuGet-пакеты; не переносить Android-типы в Domain/Application;
- не логировать/сохранять PCM/Opus, токены, ключи, полные fingerprints, IP, персональные данные;
- не ослаблять существующие тесты; device-сценарии не объявлять выполненными без реального прогона;
- коммит/пуш/тег/релиз — только по отдельному указанию владельца.

**Прогресс:**
- 2026-12-23 — git: `main` на `4e2bd66` (v0.7.7), совпадает с `origin/main`, новых коммитов нет.
  Разведка веером из 4 субагентов (конвейер Parent, конвейер Child, signaling/контракт,
  история/регрессии) подтвердила: гонка подписки Child на `SettingsReceived` до старта pump;
  повтор `Settings` привязан к PCM-кадрам (throttle 1 с); ветка паузы Child не применяет
  настройки; захват/передача не гейтятся (Child шлёт всё); `CryDetector` получает обработанный
  кадр; на Child нет индикации ИИ/настроек; ошибка `SettingsAck` убивает сессию; шумовой гейт
  слаб; v0.7.7 не проверялась на устройствах (§J пуст).
- 2026-12-23 — ответы владельца: объём — доставка + гейт передачи по плачу + реальный шумовой
  подавитель; на Child — строка индикации; «выключать микрофон» = гейт передачи по плачу
  (микрофон слушает для детектора, передача только при подтверждённом плаче с hold). Созданы
  спека и план; код не менялся — ожидается одобрение плана.
- 2026-12-23 — план одобрен; TDD-волна субагентами: RED-тесты (10 новых файлов тестов:
  `CryTransmitGateTests`, `ParentSettingsDeliveryFixTests`, `ChildSettingsPauseBranchTests`,
  `ChildCryGateCoordinatorTests`, `ParentCryGateMediaTests`, `ChildNoiseSuppressorTests`,
  `ChildSnapshotFieldsTests`, `ChildIndicatorGuardTests` и др.) → GREEN Application (таймерный
  повтор `Settings`, ранняя подписка Child, применение в ветке паузы, ошибка `SettingsAck` не
  рвёт сессию, `CryTransmitGate`, сырой PCM в детектор, шумоподавитель soft-knee, Child-поля
  снимка, окно свежести `CryState`) → GREEN UI/App (строка индикации Child в `MonitoringActivity`,
  layout, `strings.xml`). Независимое ревью: закрыты blocker/high/medium — гонка `mediaCts` при
  завершении Parent-попытки, снятие отправки `Settings` с кадрового пути, `ChildAppliedSettings`
  после фактического применения, `MarkMediaFrame` только при отправке, усилены проверки тестов
  подавителя, добавлен тест остановки во время цикла `Settings`. Флейк `ChildSettingsPauseBranchTests`
  (гонка ожидания `Connected` при ветке паузы) и таймаут харнесса 3→10 с исправлены.
  Проверки: build Release на ASCII-копии — 0 warnings/0 errors; тесты — Domain 48, Infrastructure
  322, Application 776, Architecture 250 (в репозитории с `.git`), всего **1396/1396**;
  `dotnet format --verify-no-changes --no-restore` — exit 0; уязвимых пакетов нет;
  `git diff --check` чист. Device-проверки (доставка, гейт, шумоподавитель, индикация) не
  выполнялись — ждут владельца (§J–§K). Коммит/пуш/релиз не выполнялись.

**Открытые вопросы:**
- коммит/пуш/релиз новой версии — отдельным указанием владельца;
- device-проверки (доставка, гейт, шумоподавитель, индикация) — после сборки, на устройствах владельца.

## Спека (задача 2026-12-23, доставка настроек)

`docs/superpowers/specs/2026-12-23-parent-settings-delivery-fix-design.md`

## План (задача 2026-12-23, доставка настроек)

`docs/superpowers/plans/2026-12-23-parent-settings-delivery-fix.md`

## Окно «О программе»: перенос обновлений, шаринг ссылки на релиз, выпуск v0.7.8 (2026-12-23)

`Одобрение плана: 2026-12-23, владелец: «Одобряю — приступай» — спека docs/superpowers/specs/2026-12-23-about-screen-and-release-design.md и план docs/superpowers/plans/2026-12-23-about-screen-and-release.md одобрены (включая коммит, push main и выпуск v0.7.8).`

**Цель:** убрать с главного экрана кнопку обновлений и информацию о программе, перенести их в
отдельное окно «О программе», добавить туда шаринг ссылки на последний релиз GitHub
(`https://github.com/Dzirt089/baby-monitor/releases/latest`), выпустить релиз v0.7.8 с коммитом,
пушем и контролем CI/CD.

**Что нельзя:**
- не менять: pairing-криптографию, роли Child/Parent, ApplicationId, signing secrets, протокол
  signaling v2, логику загрузки/установки обновлений;
- не добавлять NuGet-пакеты; не переносить Android-типы в Domain/Application;
- не логировать/сохранять PCM/Opus, токены, ключи, full fingerprints, IP, персональные данные;
- не ослаблять существующие тесты; обновления перенести, а не удалить;
- device-сценарии не объявлять выполненными без реального прогона.

**Прогресс:**
- 2026-12-23 — разведка 2 субагентами (UI/экраны и guard-тесты; версия/релиз/CI/CD). Текущее
  состояние: отдельного экрана «Настройки» и окна «О программе» нет; кнопка обновления —
  `updates_button` на главном экране (`MainActivity.cs:57,121-131`); «информация о программе»
  (название/версия) — на `UpdateActivity`/`DiagnosticsActivity`. В рабочей копии —
  незакоммиченные изменения D16 (доставка настроек/гейт/шумоподавитель/индикация Child,
  1396/1396 тестов) и CHANGELOG `[Unreleased]`. Созданы спека и план; код не менялся —
  ожидается одобрение плана.
- 2026-12-23 — план одобрен; TDD пулом субагентов: RED (`AppUpdateLinksTests`,
  `AboutScreenGuardTests`, правки `ScreenRedesignTests`/`ThemeResourcesTests`; 15 ожидаемых
  падений) → GREEN (`AppUpdateLinks.LatestReleasePageUrl`, `AboutActivity` + `activity_about.xml`,
  строки `about_*`, `activity_main`: `updates_button` → `about_button`, `MainActivity.OpenAbout`).
  Независимое ревью: medium по fallback шаринга закрыт (проверка `ResolveActivity` до chooser,
  catch `ActivityNotFoundException or SecurityException`), сужен catch буфера; зафиксированы low
  (дубли строк, хрупкие guard-проверки — оставлены осознанно). Релиз v0.7.8 (708): CHANGELOG
  `[0.7.8] - 2026-12-23`, README/roadmap/DECISIONS D17/чеклист §L обновлены.
- 2026-12-23 — проверки: build Release на ASCII-копии 0 warnings/0 errors; тесты Domain 48,
  Application 778, Infrastructure 322, Architecture 261 (в репозитории; manifest-тесты — на
  ASCII-копии), всего **1409/1409**; format exit 0; vuln чисто; `git diff --check` чист.
  Коммит `dd2259f`, push `main`, CI run 51503952694 — success. Тег `v0.7.8` запушен; первый
  Release run 51504713274 упал на тайминг-флейке `TlsSignalingServerAcceptTests` (HandshakeTimeout
  500 мс на нагруженном раннере) → тест стабилизирован (2 с, коммит `38f8749`, CI 51505486971 —
  success), Release workflow перезапущен: verify + publish success, GitHub Release опубликован
  (APK 46.8 МБ, `app-release.apk.sha256`, `update-manifest.json`)
  https://github.com/Dzirt089/baby-monitor/releases/tag/v0.7.8. Device-проверки About/шаринга и
  D16 — за владельцем (чеклист §J–§L).

## Спека (текущая задача)

`docs/superpowers/specs/2026-12-23-about-screen-and-release-design.md`

## План (текущая задача)

`docs/superpowers/plans/2026-12-23-about-screen-and-release.md`

## Аудит по золотому стандарту коммерческой продуктовой инженерии (2026-12-24)

`Одобрение плана: 2026-12-24, владелец: «проведи аудит по золотому стандарту продуктовой инженерии для коммерческого продукта и По лучшим практикам. Работай с пуллом агентов, с обязательной проверкой после TDD и после исправления всех - провести ДРУГИМ независимым агентом аудит проекта» — спека docs/superpowers/specs/2026-12-24-gold-standard-commercial-audit-design.md и план docs/superpowers/plans/2026-12-24-gold-standard-commercial-audit.md одобрены.`

**Цель:** аудит текущего `main` (0d73106, v0.7.8) по золотому стандарту продуктовой
инженерии для коммерческого продукта и лучшим практикам; исправление доказанных находок
по TDD пулом субагентов; независимая проверка после каждого TDD-цикла; финальный аудит
проекта другим независимым агентом.

**Что нельзя:**
- не менять: pairing-криптографию и формат QR без доказанной уязвимости, роли Child/Parent,
  ApplicationId/versionCode/подпись, signing secrets, `global.json`, privacy-инварианты
  (аудио не пишется/не логируется/не уходит в интернет), направление зависимостей слоёв;
- не добавлять NuGet-пакеты; не переносить Android-типы в Domain/Application;
- не ослаблять и не переписывать существующие тесты под код; не объявлять device-сценарии
  проверенными без реального прогона; Store/owner-gated решения не закрывать фиктивно.

**Прогресс:**
- 2026-12-24 — базовая линия `main` 0d73106: build Release 0 warnings/0 errors, тесты
  1409/1409 (Domain 48, Application 778, Infrastructure 322, Architecture 261); созданы
  спека и план; проведён аудит пулом из 6 независимых read-only агентов (домены A–F),
  отчёт `docs/operations/audit-2026-12-24-gold-standard-commercial.md` (M01–M20, I01–I11,
  P01–P06, P10–P15, U01–U20, E01–E13).
- 2026-12-24 — исправления выполнены пулом из 6 TDD-исполнителей в изолированных worktree
  (`audit/media`, `audit/infra`, `audit/platform`, `audit/pairing`, `audit/ui`, `audit/docs`)
  с независимой проверкой после каждого цикла (верификаторы; блокеры M1/M2/UI/docs
  возвращены исполнителям и закрыты). Патчи слиты в рабочую копию main без коммитов.
  После слияния выявлена и закрыта TDD гонка M16 (`ChildRuntimeSettings.WaitForChangeAsync`
  по версии) и флейки тестов (5× Application и 3× полный slnx подряд зелёные).
  Интеграционные хвосты закрыты в main: U06 (реальный `ChildCryStateReceived` в снимке,
  отчёте и UI), U17 (`null` capabilities → `ReadFailed`), I08 (`AllowAutoRedirect=false` в
  `UpdateComposition`), I09 (очистка кэша APK при старте), P14 (окружение/время в отчёте),
  U20 (feedback при недоступных системных экранах).
- 2026-12-24 — финальные проверки: build Release 0 warnings/0 errors; тесты **1606/1606**
  (Domain 48, Application 891, Infrastructure 350, Architecture 317); `git diff --check`
  чисто; уязвимых пакетов нет; `dotnet format` локально недоступен (нет SDK 10.0.400).
- 2026-12-24 — независимый финальный аудит проекта новым агентом: вердикт **PASS с
  замечаниями**; единственный high (U12: мониторинг мог стартовать во время загрузки APK,
  установка запускалась без повторной проверки) закрыт TDD: `AppUpdateCoordinator`
  перепроверяет активный мониторинг непосредственно перед `InstallAsync` через guard из
  `UpdateActivity`/`UpdateViewModel` (fail-closed, `updates.install_blocked`); также закрыты
  гонка refresh в `UpdateActivity` и изоляция подписчиков `SnapshotChanged` в сервисе.
  Итоговые проверки: build 0/0, **1606/1606** тестов (Domain 48, Application 891,
  Infrastructure 350, Architecture 317), `git diff --check` чисто, уязвимых пакетов нет.
  Открытыми честно оставлены device-only/owner-gated/Store-пункты (см. отчёт аудита).
- 2026-12-24 — коммит `66618cb`, push `main`, CI run 51546057511 — success; тег `v0.7.9`,
  Release run 51547099565 — **failure** на шаге «Verify APK metadata and signing certificate»:
  «ELF LOAD segment 0x1000 in libonnxruntime.so is not 16 KB aligned». Причина: на Linux-раннере
  в `ResolvedFileToPublish` попадали host-RID native-ассеты `Microsoft.ML.OnnxRuntime`
  (`runtimes/linux-x64/native/*.so`, 4 KB ELF) и упаковывались в APK; Android AAR при этом
  содержит 16 KB-выровненные библиотеки. `v0.7.9` не опубликован (тег оставлен, не двигается).
- 2026-12-24 — исправление: в `BabyMonitor.App.csproj` добавлен
  `<PackageReference Include="Microsoft.ML.OnnxRuntime" ExcludeAssets="native" />` — host-RID
  native-ассеты исключены, Android AAR по-прежнему подключается buildTransitive-targets пакета
  (в APK остаются `libonnxruntime.so`/`libonnxruntime4j_jni.so` arm64-v8a/x86_64, все 16 KB).
  Версия поднята до `0.7.10` (versionCode 710), CHANGELOG/README/roadmap/vision/exit report
  обновлены. Локально на SDK 10.0.400 (установлен во временный каталог): build 0/0,
  `dotnet format --verify-no-changes` exit 0, тесты 1606/1606, `git diff --check` чисто,
  локальный APK проходит `zipalign -c -P 16`.
- 2026-12-24 — коммит `76176f8`, push `main`, CI run 51552875788 — success; тег `v0.7.10`,
  Release run 51555506962 — **success** (verify + publish signed release). GitHub Release:
  https://github.com/Dzirt089/baby-monitor/releases/tag/v0.7.10 — `Радионяня 0.7.10`,
  APK 46 964 711 байт, `app-release.apk.sha256`, `update-manifest.json`
  (`versionName=0.7.10`, `versionCode=710`, `packageId=io.github.dzirt089.babymonitor`,
  `apkAssetName=io.github.dzirt089.babymonitor-Signed.apk`). Post-release smoke: SHA-256 APK
  совпадает с файлом и манифестом (`3305488ed6cc15eb69bc8d01d79944796d10dc6f802ee4e668e95dfdfe48a71e`),
  `aapt dump badging` — versionCode 710 / versionName 0.7.10, `zipalign -c -P 16` — successful,
  подпись — `CN=Baby Monitor Release, OU=Release, O=Dzirt089, C=RU` (один signer,
  SHA-256 `7704f4decb3c05946105b709c5aae5835f8083aaa772126de964542459688792`). Device-проверки
  v0.7.10 не выполнялись — ожидают владельца.

## Спека (аудит 2026-12-24)

`docs/superpowers/specs/2026-12-24-gold-standard-commercial-audit-design.md`

## План (аудит 2026-12-24)

`docs/superpowers/plans/2026-12-24-gold-standard-commercial-audit.md`

## Фоновая устойчивость сессии: обрыв/тревога при блокировке экрана или сворачивании (2026-12-24)

`Одобрение плана: 2026-12-24, владелец: «Одобряю — приступай» — спека docs/superpowers/specs/2026-12-24-background-session-resilience-design.md и план docs/superpowers/plans/2026-12-24-background-session-resilience.md одобрены (включая коммит/push и выпуск v0.7.11).`

**Цель:** исправить регрессию v0.7.9/v0.7.10: при блокировке экрана/сворачивании приложения
(не закрытии) у Parent/Child теряется связь и на Parent срабатывает тревога; вернуть стабильную
фоновую работу.

**Что нельзя:**
- не менять протокол signaling v2, pairing/криптографию, роли Child/Parent, ApplicationId,
  signing secrets; не добавлять NuGet-пакеты; не переносить Android-типы в Domain/Application;
- не логировать/сохранять PCM/Opus, токены, ключи, fingerprint, IP, персональные данные;
- не ослаблять тесты; device-сценарии не объявлять выполненными без реального прогона.

**Прогресс:**
- 2026-12-24 — `git pull --ff-only origin main` (0d73106 → 5ee7f9a; v0.7.9 аудит `66618cb`,
  v0.7.10 `76176f8`). Разведка веером из 4 субагентов (diff v0.7.9, Android lifecycle/фон,
  путь обрыва/тревоги, документы/тесты аудита). Подтверждено: (1) `ControlSendTimeout = 2 с`
  + `RunParentSettingsLoopAsync`/начальная отправка Settings теперь валят попытку
  (`SessionLost`/`failure.TrySetResult`) при фоновой задержке TLS-записи; (2) подавление
  watchdog на закрытом гейте плача зависит от свежести `CryState`/паузы ≤3 с и снимается при
  фоновой заминке кадров → `MediaFlowLost` + мгновенная тревога Parent; (3) ошибка
  heartbeat-ping сразу вызывает `FailSession` + `Abort()` signaling → обрыв у обоих; P01
  удерживает тревогу до «Понял». Созданы спека и план; код не менялся — ожидается одобрение
  плана.
- 2026-12-24 — план одобрен; TDD пулом субагентов: RED (обновлены `PeriodicSettingsFailureTests`,
  `MediaGatePauseWatchdogTests`, `ParentCryGateMediaTests`; новые `BackgroundResilienceTests`,
  Infrastructure-тест ошибки ping; 5 Application + 1 Infrastructure падений) → GREEN
  (`ParentSettingsSender`, не-фатальные ретраи Settings, gate-pause Parent без свежести / Child
  15 с, не-фатальный ping, отмена control-write без FailSession). Независимое ревью: закрыты
  2 high (отмена Settings-write в транспорте → OCE без Abort; ограничение зависших отправок
  4/30 с + наблюдение поздних отказов) и medium (catch в цикле Settings, rate-limited
  наблюдаемость, catch finally); комментарии/доки актуализированы. `MediaLoops.cs` разгружен
  вынесением отправки Settings в `ParentSettingsSender.cs` (1129 строк ≤ 1200).
  Проверки: build Release на ASCII-копии 0 warnings/0 errors; тесты Domain 48, Application 893,
  Infrastructure 352, Architecture 317 (в репозитории), всего **1610/1610**; format exit 0;
  `git diff --check` чист. Device-проверки фона — за владельцем (§M).

## Спека (предыдущая задача 2026-12-24)

`docs/superpowers/specs/2026-12-24-background-session-resilience-design.md`

## План (предыдущая задача 2026-12-24)

`docs/superpowers/plans/2026-12-24-background-session-resilience.md`

## Исправление регрессий: ducking в паре и обрыв Parent при ИИ плаче в фоне (2026-12-25)

`Одобрение плана: 2026-12-25, владелец: «Одобряю, приступай к реализации по плану» — спека docs/superpowers/specs/2026-12-25-fix-ducking-parent-resilience-design.md и план docs/superpowers/plans/2026-12-25-fix-ducking-parent-resilience.md одобрены.`
`Одобрение релиза: 2026-12-25, владелец: «Сделай коммит и запушь все изменения в main. Выпусти новую версию. Проверь CI\CD, чтобы все успешно прошло. Иначе исправляй и повторяй снова» — релиз v0.7.12 (versionCode 712) разрешён.`

**Цель:** исправить обе регрессии после v0.7.11: вернуть ducking чужих плееров при подаче звука от радионяни в паре Child+Parent и не рвать связь у Parent в фоне при включённом ИИ плаче; добавить регрессионные тесты.

**Что нельзя:**
- не менять протокол signaling v2, pairing-криптографию, роли Child/Parent, ApplicationId/versionCode/подпись, signing secrets;
- не добавлять NuGet-пакеты; не переносить Android-типы в Domain/Application;
- не логировать/сохранять PCM/Opus, токены, ключи, fingerprint, IP, персональные данные;
- не ослаблять существующие тесты; device-сценарии не объявлять выполненными без реального прогона;
- не создавать commit, branch, tag или PR без отдельного указания владельца.

**Прогресс:**
- 2026-12-25 — `git pull --ff-only origin main` (5ee7f9a → 2df829b, v0.7.11). Разбор причин: A — `CombineAttention` подавляет attention при включённом ИИ плаче/неподтверждённом `CryState`/устаревании 3 с, плюс hold-окно `CryTransmitGate` и несброс `AttentionActive` после звонка; B — фатальный `CryStateAck`, фатальный `SendControlFrameAsync`, зависание общего `_sendLock`/pong в control-pump. Созданы спека `docs/superpowers/specs/2026-12-25-fix-ducking-parent-resilience-design.md` и план `docs/superpowers/plans/2026-12-25-fix-ducking-parent-resilience.md`; код не менялся — ожидается одобрение плана.
- 2026-12-25 — Tasks 1–5 выполнены в рабочем дереве (без коммитов/тегов): Parent attention/ducking считается по фактической громкости PCM (`CombineAttention` и зависимость от `CryDetector`/`CryState` удалены; `CryDetector` Parent — только диагностика; `CryTransmitGate` на Child сохранён); `PlaybackFocusState.UpdateCallState(false)` сбрасывает `AttentionActive`, сохраняя `AttentionDesired`; ошибка/таймаут `CryStateAck` не завершает сессию Parent; `ControlWriteTimeout = 5 с`, нефатальная control-запись при живом соединении и неблокирующий pong в `GetPumpTasks` (I12–I20). Проверки: build Release 0 warnings/0 errors; тесты — Domain 48, Application 898, Infrastructure 364, Architecture 317, всего **1627/1627**; `git diff --check` чист. Обновлены CHANGELOG `[Unreleased]`, DECISIONS (D19), чеклист §N, TASK.md. Device-проверки ducking/hold и фоновой работы Parent не выполнялись — ожидают владельца (§N); версия/тег/релиз не менялись, коммит/branch/PR не создавались.
- 2026-12-25 — финальная волна по итогам независимого ревью: legacy audio focus API 24–25 (`_attentionFocusHeld` в `PlaybackFocusState`, `EndAttention().AbandonFocus` после окончания звонка), устранены дубли `ObserveFailure` фоновых ping/pong и незакрытый таймер `ControlWriteTimeout` на успешном пути, сброс `_pongPending` при отмене pong-задачи, уточнены ожидания/проверки тестов и потокобезопасность `SendCryStateAckHandler`, обновлена документация `_sendLock` и остаточного риска. Проверки: build Release 0 warnings/0 errors; тесты — Domain 48, Application 900, Infrastructure 366, Architecture 317, всего **1631/1631**; `git diff --check` чист.
- 2026-12-25 — повторное независимое ревью после исправлений: Important 1/1 и Minor 8/8 закрыты, новых Critical/Important нет; итог merge-ready, release требует device-прогона §N и незапущенных `dotnet format`/vuln-scan. Итоговый самостоятельный прогон: build Release 0 warnings/0 errors; тесты 1631/1631; `git diff --check` чист.
- 2026-12-25 — релиз v0.7.12 (versionCode 712) выпущен: коммит `421d7f2` (`release: v0.7.12 — исправление ducking и фоновой устойчивости Parent`), push `main`; CI run `51747169447` — success; тег `v0.7.12` + push; Release run `51748072497` — success; GitHub Release https://github.com/Dzirt089/baby-monitor/releases/tag/v0.7.12 — `Радионяня 0.7.12`, APK `io.github.dzirt089.babymonitor-Signed.apk` 46 968 807 байт, `app-release.apk.sha256`, `update-manifest.json` (`versionName=0.7.12`, `versionCode=712`, `packageId=io.github.dzirt089.babymonitor`, `apkAssetName=io.github.dzirt089.babymonitor-Signed.apk`). Post-release smoke: SHA-256 APK совпадает с файлом и манифестом (`89a62b579ea963517068141964348df16def2d7fee43ca5b26073ff94127b8e3`), `https://github.com/Dzirt089/baby-monitor/releases/latest/download/update-manifest.json` отдаёт 0.7.12/712. Device-проверки v0.7.12 не выполнялись — ожидают владельца (§N).

**Открытые вопросы:**
- device-проверка ducking и фонового режима на устройствах владельца (§N);
- коммит/пуш/тег/релиз — только по отдельному указанию владельца.

## Спека (текущая задача)

`docs/superpowers/specs/2026-12-25-fix-ducking-parent-resilience-design.md`

## План (текущая задача)

`docs/superpowers/plans/2026-12-25-fix-ducking-parent-resilience.md`

## ИИ плач на Parent: обрыв связи при сворачивании/блокировке в фоне (2026-12-26)

`Одобрение плана: 2026-12-26, владелец: «приступай» — спека docs/superpowers/specs/2026-12-26-cry-gate-background-stability-design.md и план docs/superpowers/plans/2026-12-26-cry-gate-background-stability.md одобрены.`

**Цель:** устранить обрыв связи Child↔Parent при сворачивании приложения или блокировке
телефона Parent, когда на Parent включено распознавание плача (ИИ): сохранить живучесть
фоновой сессии и не поднимать тревогу.

**Что нельзя:**
- не менять: протокол signaling v2, pairing-криптографию, роли Child/Parent, ApplicationId/подпись,
  signing secrets; не добавлять NuGet-пакеты; Android-типы не переносить в Domain/Application;
- не логировать/сохранять PCM/Opus, токены, ключи, fingerprint, IP, персональные данные;
- не ослаблять существующие тесты; device-сценарии не объявлять выполненными без реального прогона;
- не создавать commit, branch, tag или PR без отдельного указания владельца.

**Прогресс:**
- 2026-12-26 — `git pull --ff-only origin main` (`2df829b` → `20eaf7a`, v0.7.12 от 2026-12-25).
  На подключённом Child-устройстве (CTR-LX1, `WKUYD22914002755`) установлена 0.7.12 (versionCode
  712, установка 2026-12-26 17:08); logcat 17:08–17:14 показывает тестовую сессию с многократными
  реконнектами (повторные `registerService`/`unregisterService` NSD, 7 раз за 6 минут) — обрыв
  воспроизводится и на v0.7.12. Parent-устройство по adb не подключено.
- 2026-12-26 — разведка 3 субагентами (Parent-конвейер/ИИ, Android-жизненный цикл/сервис,
  Child-гейт/история) + чтение кода. v0.7.12 уже закрыл `CryStateAck`/control-write/pong, но
  остались: (1) при закрытом ИИ-гейте Child не шлёт ни одного RTP-кадра → у Parent нет активного
  аудиовыхода и удержания CPU (нет `WAKE_LOCK`), поэтому сворачивание/блокировка замораживает
  фоновый процесс и через `HeartbeatTimeout = 15 с` рвёт сессию (при выключенном ИИ звук идёт
  непрерывно — фон работал); (2) `TrySendChildCryStateAsync` на Child остался фатальным
  (`SessionLost`) и блокирует 20-мс аудио-цикл до 5 с; (3) `CryDetector` на Parent бесконечно
  пересчитывает застывшее окно раз в 200 мс, когда новые кадры не приходят. Созданы спека
  `docs/superpowers/specs/2026-12-26-cry-gate-background-stability-design.md` и план
  `docs/superpowers/plans/2026-12-26-cry-gate-background-stability.md`; код не менялся —
  ожидается одобрение плана.
- 2026-12-26 — план одобрен («приступай»). TDD пулом субагентов: RED (5 падений Child-тестов) →
  GREEN (тишина при закрытом гейте, bounded-канал + нефатальный `PumpChildCryStateAsync`,
  наблюдение брошенной отправки) → RED→GREEN `CryDetector` (пропуск по неизменному содержимому
  окна, сброс кэша в `ResetConfirmation`) → RED→GREEN `PARTIAL_WAKE_LOCK`
  (`MonitoringForegroundService`, `WAKE_LOCK` в манифесте, guard-тест, D20, privacy/data-safety).
  Независимое ревью: закрыты high (гонка release wake lock под `_sync`), medium (реальный
  пропуск по содержимому окна), low (наблюдение брошенной send-задачи, флейк
  `ChildPauseBranchCryTests`).
- 2026-12-26 — финальные проверки в ASCII-копии: build Release 0 warnings/0 errors; тесты —
  Domain 48, Architecture 317, Infrastructure 366, Application 909, всего **1640/1640**;
  `dotnet format --verify-no-changes --no-restore` exit 0; уязвимых пакетов нет; `git diff --check`
  чист;   `MediaLoops.cs` 1167 строк. Device-проверки не выполнялись — ожидают владельца (§O).
  На этом этапе коммит/пуш/релиз не выполнялись.
- 2026-12-26 — релиз v0.7.13 (versionCode 713) выпущен: коммит `b11c1b1` (`release: v0.7.13 —
  устойчивость Parent в фоне при ИИ плаче (тишина keepalive, CryState pump, CryDetector,
  wake lock)`), push `main`; CI run `51992688607` — success; тег `v0.7.13` + push; Release run
  `51993393897` — success; GitHub Release https://github.com/Dzirt089/baby-monitor/releases/tag/v0.7.13
  — `Радионяня 0.7.13`, APK `io.github.dzirt089.babymonitor-Signed.apk` 46 972 903 байт, SHA-256
  `86d8093c805b44da991a51ac6a3f152c40342cd135b473ae4660ef6ee5f99757` (совпадает с
  `app-release.apk.sha256` и `update-manifest.json`), `update-manifest.json` (`versionName=0.7.13`,
  `versionCode=713`); `releases/latest/download/update-manifest.json` отдаёт 0.7.13/713.
  Device-проверки v0.7.13 не выполнялись — ожидают владельца (§O).

**Открытые вопросы:**
- device-проверка v0.7.13 (Parent + ИИ плача, §O) — за владельцем (Parent сейчас не подключён по adb).

## Спека (текущая задача)

`docs/superpowers/specs/2026-12-26-cry-gate-background-stability-design.md`

## План (текущая задача)

`docs/superpowers/plans/2026-12-26-cry-gate-background-stability.md`

## Настройки: «Настройка батареи», мастер первого запуска и выбор темы (2027-01-01)

`Одобрение плана: 2027-01-01, владелец: «приступай» — спека docs/superpowers/specs/2027-01-01-settings-battery-theme-design.md и план docs/superpowers/plans/2027-01-01-settings-battery-theme.md одобрены.`
`Одобрение релиза: 2027-01-02, владелец: «Запушш и комить в гит с выпуском новой версии. Убедись, что CI\CD прошли и проверь это.» — релиз v0.7.14 (versionCode 714) разрешён.`

**Цель:** вынести карточку батареи из «Режима родителя» в отдельный пункт «Настройки» →
раздел «Настройка батареи» (доступен всем), добавить пункты «Работа в фоне», «Автозагрузка»,
«Косвенный запуск» с переходами в системные/OEM-экраны и статусами, мастер настройки батареи
при первом запуске после обучения с минимумом действий и без новых опасных разрешений, а
также выбор темы «Системная / Светлая / Тёмная» в настройках.

**Что нельзя:**
- не менять: протокол signaling v2, pairing-криптографию, роли Child/Parent, ApplicationId/
  подпись, signing secrets; не добавлять NuGet-пакеты и разрешения
  (`REQUEST_IGNORE_BATTERY_OPTIMIZATIONS`, `RECEIVE_BOOT_COMPLETED` и т.п.), не добавлять
  AppCompat/AndroidX Material;
- не переносить Android-типы в Domain/Application; не логировать/сохранять PCM/Opus, токены,
  ключи, fingerprints, IP, персональные данные;
- не запускать микрофон/мониторинг автоматически после перезагрузки (правило `MOBILE.md`);
- не ослаблять существующие тесты; device-сценарии не объявлять выполненными без реального
  прогона; коммит/пуш/релиз — только по отдельному указанию владельца.

**Прогресс:**
- 2027-01-01 — разведка веером субагентов (экран настроек/«Режим родителя» и стор;
  батарея/фон/онбординг; ресурсы/темы/guard-тесты; точки правок) и веб-проверка Android API
  (тема без AppCompat, OEM-интенты, package visibility, статусы батареи/OEM). Получены ответы
  владельца на 4 уточняющих вопроса. Созданы спека
  `docs/superpowers/specs/2027-01-01-settings-battery-theme-design.md` и план
  `docs/superpowers/plans/2027-01-01-settings-battery-theme.md`; код не менялся — ожидается
  одобрение плана.
- 2027-01-01 — Task 1–5 выполнены в рабочем дереве (без коммитов): RED-тесты
  (`SettingsBatteryThemeGuardTests`, обновлённые guard-тесты экранов/ресурсов/manifest) →
  GREEN: экран `SettingsActivity` + `activity_settings.xml` с кнопкой «Настройки» на главном
  для всех ролей, перенос карточки батареи из `MonitoringActivity`, пункты «Работа в фоне»,
  «Автозагрузка», «Косвенный запуск» (`BatteryStatusText`, единая строка
  `settings_battery_status_check_settings`, `SettingsUnavailableToast`), мастер
  `BatterySetupActivity` (3 шага, `battery_setup_seen`, `OnSaveInstanceState`, MarkSeen на
  «Готово»/«Пропустить»/Back на первом шаге/Up), адаптер `AndroidBatterySettings` (без новых
  permissions/`<queries>`/`resolveActivity`, OEM-интенты + fallback), `ThemeSettingsStore`
  (`theme_mode`) и `ThemedActivity` (`UiMode.NightMask`/`NightYes`/`NightNo`,
  `EnsureThemeCurrent`, ранний выход из `OnResume`), `PermissionActivity`/`TutorialActivity`
  наследуют `ThemedActivity`; старые battery-проверки разделены (карточка → настройки,
  KeepScreenOn → мониторинг).
- 2027-01-01 — независимое ревью: закрыты замечания по жизненному циклу темы
  (`EnsureThemeCurrent`/`_themeRecreateRequested`, ранний выход до `base.OnResume`), единому
  маппингу статусов батареи, удалению дублей и мёртвых строк, сужению catch в адаптере,
  отказу от `NewTask` и др.
- 2027-01-01 — проверки: build Release на ASCII-копии — 0 warnings/0 errors;
  `dotnet test BabyMonitor.slnx --no-build -c Release` — Domain 48/48, Architecture 333/333,
  Infrastructure 366/366, Application 909/909, всего **1656/1656**;
  `dotnet format BabyMonitor.slnx --verify-no-changes --no-restore` — exit 0;
  `dotnet list BabyMonitor.slnx package --vulnerable --include-transitive` — уязвимых пакетов
  нет (exit 0). Коммит/пуш/релиз не выполнялись; device-проверки (OEM-экраны, мастер, тема) —
  за владельцем (чеклист §P), статус PASS не заявляется.
- 2027-01-02 — подготовка релиза v0.7.14 (versionCode 714): версия 0.7.14/714 поднята в
  Directory.Build.props, CHANGELOG (раздел [0.7.14] - 2027-01-02, Verification 2027-01-02),
  README и roadmap обновлены; локальные проверки после bump на свежей ASCII-копии: build Release
  0 warnings/0 errors, тесты Domain 48/48, Architecture 333/333, Infrastructure 366/366,
  Application 909/909 — всего **1656/1656**, `dotnet format --verify-no-changes` exit 0,
  `dotnet list package --vulnerable --include-transitive` — уязвимых пакетов нет, `git diff
  --check` чист.
- 2027-01-02 — релиз v0.7.14 выпущен: коммит `1c768dc` (`release: v0.7.14 — настройки
  батареи, мастер первого запуска и выбор темы`), push `main`; CI run `53238588094` — success
  (`Build, tests and debug APK`); тег `v0.7.14` + push; Release run `53239150742` — success
  (`Verify build and tests`, `Publish signed release`); GitHub Release
  https://github.com/Dzirt089/baby-monitor/releases/tag/v0.7.14 — `Радионяня 0.7.14`, APK
  `io.github.dzirt089.babymonitor-Signed.apk` 47 005 832 байт, SHA-256
  `0bcdcf35a197da8e52898aded80c57ce3e1dad937c4d3340c14856ceea528aad` (совпадает с
  `app-release.apk.sha256` и `update-manifest.json`), `update-manifest.json` (`versionName=0.7.14`,
  `versionCode=714`, `sizeBytes=47005832`); `releases/latest/download/update-manifest.json`
  отдаёт 0.7.14/714. Post-release smoke: `aapt dump badging` — versionCode 714/versionName
  0.7.14, minSdk 24/targetSdk 36; `zipalign -c -P 16 4` — успешно; `apksigner verify
  --print-certs` — один signer `CN=Baby Monitor Release, OU=Release, O=Dzirt089, C=RU`,
  SHA-256 `7704f4decb3c05946105b709c5aae5835f8083aaa772126de964542459688792`. Device-проверки
  v0.7.14 не выполнялись — ожидают владельца (чеклист §P), статус PASS не заявляется.

**Открытые вопросы:**
- device-проверка OEM-экранов (Huawei/Honor/Xiaomi/Samsung и др.), мастера и смены темы на
  всех экранах — на устройствах владельца (чеклист §P);
- Store-этап и остальные owner-gated device-проверки — по отдельному решению владельца.

## Спека (текущая задача, 2027-01-01)

`docs/superpowers/specs/2027-01-01-settings-battery-theme-design.md`

## План (текущая задача, 2027-01-01)

`docs/superpowers/plans/2027-01-01-settings-battery-theme.md`
