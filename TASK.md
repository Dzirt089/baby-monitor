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

**Открытые вопросы:** Store-этап отложен по решению владельца; device-проверки новых функций —
на другой машине владельца и фиксируются в чеклисте без статуса PASS.

---

## Одобрение

`Одобрение плана: 2026-12-16, владелец: «давай разделим, сейчас реализуем и фиксируем везде реализацию "Семейный продукт", а затем уже стор» — спека и план 2026-12-16-family-product одобрены.`
`Одобрение плана: 2026-12-16, владелец: «приступай к реализации» — спека docs/superpowers/specs/2026-12-16-family-product-gold-audit.md и план docs/superpowers/plans/2026-12-16-family-product-gold.md одобрены (включая оффлайн-нейродетектор плача на телефоне, D14).`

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

- **Сделано:** семейные инженерные и UI/UX изменения реализованы в рабочем дереве
  `feature/gold-standard`; Store-этап (раздел 3 аудита) отложен владельцем; ревью-замечания
  закрыты.
- **Чем проверено:** build Release 0 warnings/0 errors; `dotnet test` — Domain 48, Architecture 119,
  Infrastructure 232, Application 437, всего **836/836**; `dotnet format --verify-no-changes` на
  временной копии без `global.json` — exit 0; `dotnet list package --vulnerable --include-transitive`
  — уязвимых пакетов нет (exit 0); `git diff --check` — exit 0. Device-прогон новых функций не
  выполнялся.
- **Проверить руками сверх критериев:** device-чеклист из спеки (§G
  `docs/operations/device-test-checklist-v0.3.0.md`).
