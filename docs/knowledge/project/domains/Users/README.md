# Domain Spec: Users

## Aggregates

- `MemeUser` — учётная запись пользователя (профиль, идентификация)
- `MemeUserSettings` — настройки пользователя 1:1 к MemeUser

## MemeUser

### Fields

| Field | Type | Notes |
|-------|------|-------|
| Id | `MemeUserId` | Strongly typed, wraps `long` |
| Username | `string` | Уникальный |
| Email | `string` | Уникальный |
| IsEmailVerified | `bool` | Поле `DbMemeUser`; выставляется при подтверждении регистрации. Миграции нет. |
| AvatarUrl | `string?` | |
| CreatedAt | `DateTimeOffset` | |

### Queries

- `GetAsync(MemeUserId)` → `MemeUser?`
- `IsLoginAvailableAsync(Login)` и `IsEmailAvailableAsync(Email)` → `bool`. Это проверка доступности на момент запроса, а не резервирование логина или адреса.

### Commands

- `SignUpAsync(SignUpCommand)` → `SignUpResult` с полем `Status: SignUpStartingStatus`: `AwaitingConfirmation`, `LoginOrEmailUnavailable` или `TryAgainLater`. При создании запись остаётся неподтверждённой; пароль не возвращается в профиль.
- `ConfirmSignUpAsync(ConfirmSignUpCommand)` — проверяет код регистрации для текущей сессии, подтверждает email и выполняет вход через Fusion.
- `SignInAsync(SignInCommand)` → `SignInResult`. При верном пароле результат указывает, какой код подтвердить: `AwaitingSignInConfirmation` для входа или `AwaitingSignUpConfirmation` для завершения регистрации. Возможны также `InvalidCredentials` и `TryAgainLater`.
- `ConfirmSignInAsync(ConfirmSignInCommand)` — проверяет код входа для текущей сессии и выполняет вход в аккаунт с уже подтверждённым email.

Все четыре обработчика локальные, без публичной точки входа.

Операции изменения и удаления профиля в прежнем виде удалены; будущая
политика изменения подтверждённого email и удаления аккаунта не определена.

## MemeUserSettings

### Fields

| Field | Type | Notes |
|-------|------|-------|
| MemeUserId | `MemeUserId` | PK + FK, wraps `long` |
| Theme | `Theme` (enum) | Light / Dark / System |

### Queries

- `GetAsync(MemeUserId)` → `MemeUserSettings?`

### Commands

- `UpdateAsync(UpdateMemeUserSettingsCommand)` → `MemeUserSettings`
