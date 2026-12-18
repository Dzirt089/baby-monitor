# Release workflow: выбор подписанного AAB (fix падения v0.7.0)

## Причина
`dotnet publish ... -p:AndroidPackageFormat=aab -o artifacts/store-aab` создаёт несколько
файлов: `io.github.dzirt089.babymonitor-Signed.aab`, `io.github.dzirt089.babymonitor.aab`
и `io.github.dzirt089.babymonitor-Signed.apk`. Строка
`AAB="$(ls artifacts/store-aab/*.aab)"` получала две строки, из-за чего
`test -s "$AAB"` завершался с кодом 1 без вывода и `set -e` роняло шаг
`Publish signed store AAB` ещё до проверки подписи. `Upload store AAB` при этом
забирал бы и неподписанный AAB.

Вторая проблема того же шага: `jarsigner -verify -strict` завершается с кодом 4 и пишет
`jar verified, with signer errors.` для self-signed Android-сертификата, поэтому проверка
`$VERIFY_STATUS -ne 0` / точной строки `jar verified.` тоже уронила бы релиз. Для AAB
используется `jarsigner -verify` без `-strict`; целостность проверяется по точной строке
`jar verified.`, а debug-сертификат — через `jarsigner -verify -verbose -certs`.

## Решение
Выбирать только `*-Signed.aab`, считать SHA-256 и загружать в artifact только его;
использовать `jarsigner -verify` без `-strict`. Добавить guard-тест `StoreReadinessTests`
на наличие `*-Signed.aab` в шаге/пути загрузки и запрет `jarsigner -verify -strict`.
Поскольку тег `v0.7.0` уже запушен (теги не двигаются по release-runbook), исправить
выпуск новой версией `v0.7.1` с обновлением `Directory.Build.props` и `CHANGELOG.md`.

## Проверка
- Guard-тест падает до правки workflow и проходит после.
- Локально проверен вывод `dotnet publish -p:AndroidPackageFormat=aab` (два `.aab`).
- После пуша в main — зелёный CI; тег `v0.7.1` → зелёный Release workflow и GitHub Release.
