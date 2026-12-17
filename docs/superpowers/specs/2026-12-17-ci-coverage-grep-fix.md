# CI: разбор строки Line coverage из ReportGenerator TextSummary

## Причина падения CI
`reportgenerator` с `-reporttypes:TextSummary` пишет строку покрытия с ведущими пробелами:
`  Line coverage: 87.3%`. Шаг `Enforce line coverage threshold (60%)` искал её через
`grep -E '^Line coverage:'`, не находил, а из-за `set -euo pipefail` завершался с exit 1
молча — до вывода «Measured line coverage» и собственного сообщения об ошибке.
Фактическое покрытие на main: 87.3% (ReportGenerator MultiReport, 4 отчёта).

## Исправление
Разрешить ведущие пробелы в grep/sed и добавить `|| true` в конвейер, чтобы при отсутствии
строки срабатывал явный диагностический `if [ -z "$line_coverage" ]`. Порог 60% не меняется.

## Проверка
- Локально: прежний конвейер на `Summary.txt` завершается exit 1; исправленный печатает 87.3%
  и проходит проверку порога.
- После пуша в main — новый запуск CI зелёный по шагу `Enforce line coverage threshold (60%)`.
