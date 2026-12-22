# План: обновления по мобильной сети

Спека: `docs/superpowers/specs/2026-12-22-updates-mobile-network-design.md`.

1. RED: переписать Wi-Fi-only тесты `AppUpdateCoordinatorTests` под новую политику (проверка и
   скачивание без Wi-Fi/connectivity; ошибки сети приходят от источника/загрузчика) — тесты
   должны упасть до правки координатора.
2. GREEN: убрать `IConnectivityMonitor`/Wi-Fi gate и `CheckLanNetworkAsync` из
   `AppUpdateCoordinator`, удалить `NoWifi` из `AppUpdateErrorCodes`, обновить `UpdateComposition`.
3. Обновить строки `update_auto_check`/`update_network_note`; актуализировать комментарии
   MainActivity/UpdateComposition и документацию (ADR-0012, spec 009, roadmap, README, CHANGELOG,
   TASK).
4. Прогнать build Release, все тесты, format-check на копии без global.json, vuln scan,
   `git diff --check`.
5. Закоммитить и запушить в `main`, дождаться зелёного CI; затем выпустить тег `v0.7.6`,
   проследить Release workflow и проверить артефакты (этот фикс входит в ещё не выпущенный 0.7.6).
