# Исправление Release workflow: формат вывода apksigner (v0.7.5)

Дата: 2026-12-22. Основание: владелец «Проследи CI/CD чтобы успешно прошло, при ошибках — исправляй».

## Причина

Release run `51041403591` по тегу `v0.7.4` успешно прошёл verify и собрал подписанный APK, но
шаг «Verify APK metadata and signing certificate» упал:
`Expected exactly one APK signer, found 0`.

На runner установлен build-tools 37.0.0; его `apksigner verify --print-certs` печатает
`V3.0 Signer: certificate DN: ...` / `V3.0 Signer: certificate SHA-256 digest: ...`, а скрипт
искал только старый префикс `Signer #1 certificate ...`. Пакет и подпись корректны
(versionCode 704, versionName 0.7.4, release-сертификат).

## Решение

- Разбирать общие строки `certificate DN:` и `certificate SHA-256 digest:` (подходят для обоих
  форматов, включая старый `Signer #1 ...` и новый `V3.0 Signer: ...`), сохраняя требование
  ровно одного signer и проверку DN на debug-сертификат.
- Добавить architecture guard-тест, который извлекает regex подсчёта signer'ов из workflow и
  проверяет его на обоих форматах вывода, а также запрещает привязку извлечения DN/SHA к
  старому префиксу `^Signer #`.
- Тег `v0.7.4` не двигать и не удалять (правило runbook); неудачный выпуск не создал GitHub
  Release. Исправление выпускается как `v0.7.5` (versionCode 705), с сохранением записи 0.7.4
  в CHANGELOG.
