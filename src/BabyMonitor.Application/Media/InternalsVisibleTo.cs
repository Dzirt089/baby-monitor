using System.Runtime.CompilerServices;

// Тесты Application проверяют внутренние контракты media-слоя (версионное ожидание Settings),
// не расширяя публичный API приложения.
[assembly: InternalsVisibleTo("BabyMonitor.Application.Tests")]
