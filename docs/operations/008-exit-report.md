# 008 Exit Report — Release readiness & distribution (черновик)

> Черновик. Статусы owner-gated пунктов честные: ничего из внешнего не закрыто фиктивно.
> Стор не публикован; AAB/CI и внешние проверки — на другой машине.

## Что готово

- **Phase 0–3** выполнены: базовая цепочка, UI/тема, инженерный стандарт, подготовка к стору.
- **Side-load releases** работают: v0.2.0/v0.3.0/v0.3.1 (и далее v0.4.x–v0.6.0) через GitHub
  Releases — подписанный APK + SHA-256.
- **Release gates**: build Release (warnings as errors), тесты, format, vuln scan, architecture
  tests, CI.
- **Документы Phase 3**: legal (privacy, terms/disclaimer), store-досье (README, listing,
  data-safety, assets checklist), store-release-runbook.
- **AAB-сборка**: dry-run и подписанный store AAB в release workflow (артефакты
  `release-dry-run-aab`, `store-aab`; AAB не публикуется в GitHub Release). Сами шаги workflow
  проверяются на другой машине/CI (signing secrets и Android SDK здесь недоступны).
- **Release-документы 008**: release-runbook, store-release-runbook, THIRD-PARTY-NOTICES
  актуализированы; owner-gated пункты не закрыты.

## Что owner-gated / blocked

- **T004** — ротация secrets/keystore: только владелец.
- **T006** — решение по лицензии проекта.
- **T010** — публичная видимость репозитория/релизов.
- **T011** — Google Play/маркеты/платные сервисы.
- **T013** — version policy и major 1.0.0.
- **AC-006** — signing chain/secrets rotation (проверка — владелец).
- **AC-009** — решение владельца по публичности/Play/major.
- Выбор магазина, контактный email/сайт, публикация, **Play App Signing** — owner-gated.
- Стор **не опубликован**: публикация, загрузка AAB, заполнение Data Safety/FGS — только
  владелец вручную после решения.

## Риски

- **SIPSorcery Additional Use Restriction** — лицензия с дополнительным ограничением
  использования; **проверить перед публикацией** (владелец/юрист).
- **`REQUEST_INSTALL_PACKAGES`** и side-load автообновление могут конфликтовать с политикой
  магазина (Google Play).
- **Play App Signing** / смена подписи: меняет сертификат и может сломать side-load
  автообновление.
- **Device-матрица 007**: OEM/soak/a11y/calls/BT/TalkBack и т. п. не пройдены — не заявлять
  выполненными.
- **Юридическая проверка** privacy/terms владельцем/юристом до публикации.
- Контакты (email/сайт) не указаны; контакт — GitHub Issues.

## Ограничения

- Store approval, device-проверки и юридическая экспертиза не выполнялись здесь; внешние
  проверки (Android/AAB/CI/store/device) — на другой машине у владельца.
- В этом окружении бегут только build/test/format-подобные проверки (SDK 11); AAB/подпись,
  YAML-lint workflow и store-review — на другой машине.
- Не отмечены выполненными: T003 (нет полной процедуры ротации keystore/dry-run после неё),
  T005 (rollback описан лишь частично), T007 (SIPSorcery restriction помечена, но лицензия проекта
  — T006 — не решена), T013 (version policy 1.0.0), T014 (incident runbook — черновик),
  T015 (финальный release checklist не создан). T010/T011 остаются blocked, AC-006/AC-009 — открыты.
