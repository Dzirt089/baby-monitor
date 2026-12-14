# backend.md — правила кода на C#/.NET

> **Стек:** .NET 10 (LTS до 14.11.2028), C# 14. DDD обязателен.
> **Среда:** Windows Server 2019, IIS, SQL Server 2012 Express. Docker, Kafka, Kubernetes — нет.
> **Главное:** перед кодом открой 2–3 файла из `samples/` и повтори их форму.

---

## 1. Слои

```
Domain  ←  Application  ←  Infrastructure/Persistence  ←  Web
```

- **Domain** — агрегаты, ValueObject, Enumeration, события, интерфейсы репозиториев.
- **Application** — хендлеры, валидаторы, порты внешних сервисов.
- **Infrastructure / Persistence** — EF Core, HTTP-клиенты, Outbox.
- **Web** — эндпоинты и страницы. Только вызов сценария, без логики.

**Запрет:** домен не знает про базу, HTTP и медиаторы.

---

## 2. Домен

Базовые классы **не писать** — копировать из `samples/Root/`:
`Entity`, `ValueObject`, `Enumeration`, `IAggregateRoot`, `DomainException`.

- **Агрегат** — граница инвариантов и транзакции. Один `SaveChanges` на сценарий.
- **Ссылки между агрегатами — только по ID**, не объектом.
- **ValueObject** — неизменяемый, фабрика `Create` с проверками. Сравнение **только через `.Equals()`**: операторов `==` у него нет.
- **Enumeration** — вместо `enum` для статусов. В БД писать `Name`, не `Id`.
- **Событие** — `sealed record`, поднимается внутри агрегата.
- Инвариант живёт в агрегате, а не в хендлере и не в контроллере.

---

## 3. Приложение

- Один сценарий — один хендлер.
- CQRS — только когда есть причина. Чтение можно делать прямыми проекциями в DTO, без домена.
- Запись — только через методы агрегата.
- Медиатор не обязателен.

---

## 4. База данных

- Свой `DbContext` на модуль.
- Чтение — `AsNoTracking()`. Несколько `Include` — `AsSplitQuery()`.
- Пагинация только с `OrderBy`, иначе страница «плывёт».
- Ключи — `int`/`long` IDENTITY. `Guid.NewGuid()` в кластерном ключе — нельзя.
- Миграции применяются командой, не при старте приложения.

---

## 5. SQL Server 2012 — границы

**Нельзя** (появилось позже): `OPENJSON`, `JSON_VALUE`, `JSON_MODIFY`, `FOR JSON`,
`STRING_AGG`, `STRING_SPLIT`, `TRIM`, `CONCAT_WS`, `AT TIME ZONE`, `CREATE OR ALTER`,
`DROP IF EXISTS`, временные таблицы версий, `DATETRUNC`, `GENERATE_SERIES`, `LEAST` / `GREATEST`.

**Можно:** `IIF`, `CHOOSE`, `CONCAT`, `LAG` / `LEAD`, `OFFSET/FETCH`, `THROW`, `EOMONTH`.

**Обязательная настройка EF.** EF Core 8+ переводит `Contains` в `OPENJSON`, а на 2012 его нет:

```
builder.Services.AddDbContext<AppDbContext>(options =>
	options.UseSqlServer(connectionString, sql => sql
		.TranslateParameterizedCollectionsToConstants()));
```

Ещё нельзя: `ToJson()` и `OwnsOne(...).ToJson()` в EF — им нужен `JSON_MODIFY`.

---

## 6. Ошибки

- Ожидаемый отказ — `Result<T>`, не исключение.
- Нарушение правила домена — `DomainException`.
- 408 / 425 / 429 / 5xx — `RetryableExternalServiceException`. Прочие 4xx — `ExternalBusinessException`.
- `catch (Exception) { }` — запрещено. Проглоченная ошибка = дефект.
- Маппинг в HTTP — в одном месте, не в каждом эндпоинте.

---

## 7. Асинхронность

- Запрещено: `async void`, `.Result`, `.Wait()`, `.GetAwaiter().GetResult()`.
- `CancellationToken` — у любого I/O, имя параметра `token`.
- `DateTime.UtcNow` → `TimeProvider` (иначе не тестируется).
- Конкурентная запись — `RowVersion`, а не `lock`.
- Захват работы несколькими экземплярами — lease в БД, а не в памяти.

---

## 8. Стиль — повторять `samples/`

- Табы, скобки Allman, `file-scoped` namespace.
- `sealed` на всём, что не предназначено для наследования.
- Параметр лямбды — `_`, если не используется.
- Проверки входа: `ArgumentNullException.ThrowIfNull(x, nameof(x))`,
  `ArgumentException.ThrowIfNullOrWhiteSpace`, `ArgumentOutOfRangeException.ThrowIfNegativeOrZero`.
- Коллекции: `private readonly List<T> _items = [];` и
  `public IReadOnlyList<T> Items => _items.AsReadOnly();`
- Приватный конструктор для EF + статическая фабрика `Create(...)`.
- XML-доки на русском. Комментарии объясняют **почему**, а не что.

---

## 9. Тесты

- `xunit.v3`. Assertions — `Shouldly` или `AwesomeAssertions`
  (FluentAssertions 8+ — платная лицензия).
- Домен тестируется без БД и без моков: агрегат — обычный объект.
- Имя теста — сценарий плюс ожидание.
- **Тест сначала падает, потом код.** Тест, который зелёный всегда, ничего не проверяет.
- **Неуспешные сценарии обязательны.** Модель хорошо пишет «всё ок» и плохо — отказы:
  нет прав, повторный вызов, чужие данные, гонка. Их перечислять явно.
- **Тест не переписывается, чтобы стать зелёным.** Упал — разбираемся.
- «Покрытие» не критерий. Критерий — перечисленные граничные случаи.
- Конкурентность проверяется многократным прогоном (несколько раз подряд, при наличии — параллельно).

---

## 10. Веб и десктоп

**Blazor / Razor.** `DbContext` не живёт в компоненте — использовать `IDbContextFactory<T>`.
Проверка прав — на сервере, скрытая кнопка не защита. Бизнес-логики в `PageModel` нет.

**WPF.** MVVM и `CommunityToolkit.Mvvm` (`[ObservableProperty]`, `[RelayCommand]`).
`async void` — только обработчики событий, всегда с `try/catch`. UI меняем только в UI-потоке.
NativeAOT в WPF на .NET 10 **не поддерживается**.

---

## 11. Стоп-лист

`async void` · `.Result` / `.Wait()` · `catch` без лога · публичные поля · `DateTime.Now` ·
`new HttpClient()` · `List<T>` из публичного API · магические строки · `==` для ValueObject ·
бизнес-логика в контроллере, странице или воркере · секреты в коде · Docker / Kafka / Kubernetes ·
`OPENJSON` · `Database.Migrate()` при старте · правка тестов под код ·
чтение `.env` и секретов · выдуманные API вместо проверенной документации.

---

## 12. Если непонятно

1. Открой `samples/` — 2–3 ближайших файла, повтори структуру.
2. Спроси. Не догадывайся.
3. Если спросить нельзя — реши и запиши в `DECISIONS.md`: что, почему, как.
