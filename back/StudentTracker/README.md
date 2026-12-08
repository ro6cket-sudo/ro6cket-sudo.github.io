# StudentTracker на PostgreSQL

Эта ветка содержит HTTP API на ASP.NET Core. Для проверки новых сценариев используйте HTTP-клиент или прогон ниже. Описание предметных правил, принятых расхождений и проверок находится в файле [Сверка со схемами](Сверка_со_схемами.md).

## Запуск

Требуются .NET 10 и PostgreSQL. Создайте пустую базу и отдельную учётную запись PostgreSQL с правами на эту базу. Следующий пример выполняется из корня клона в PowerShell. Значения в угловых скобках заменяются своими.

~~~powershell
$env:ConnectionStrings__StudentTracker = 'Host=127.0.0.1;Database=studenttracker;Username=studenttracker;Password=<пароль PostgreSQL>'
$env:Database__Migrate = 'true'

$env:ProvisionedAccounts__0__Username = 'leader'
$env:ProvisionedAccounts__0__Email = 'leader@example.test'
$env:ProvisionedAccounts__0__FullName = 'Руководитель'
$env:ProvisionedAccounts__0__Password = '<пароль StudentTracker длиной от 12 символов>'

dotnet run --project back/StudentTracker/StudentTracker
~~~

В локальном профиле Development API доступен по адресу `http://localhost:8080/api/`, Swagger по `/swagger`. Для запросов к API используйте HTTP Basic с именем и паролем StudentTracker. `ProvisionedAccounts` создаёт заранее известных пользователей с хешами паролей. Для второго пользователя добавляется индекс `1`, для третьего `2`. Повторный старт с той же парой никнейм и email сохраняет существующую запись. HTTP Basic доступен через HTTPS и на loopback в Development.

`Database__Migrate=true` применяет миграции при старте. Для отдельного шага миграции используйте `dotnet ef database update --project back/StudentTracker/StudentTracker` с той же строкой подключения. Состояния прежнего in-memory прототипа были тестовыми и не образуют источник для миграции данных.

### Почта приглашений

Для проверки без внешней отправки создайте локальную папку и задайте `Email__From` и `Email__PickupDirectory`. Рабочий SMTP настраивается через `Email__Host`, `Email__Port`, `Email__EnableSsl`, `Email__Username` и `Email__Password`. Входящие приглашения и внутренние уведомления доступны через API сразу после фиксации команды. Почтовые попытки сохраняются в базе и выполняются в фоне с повтором при сбое.

### HTTP-контракты

- Список проектов и входящие приглашения доступны через `GET /api/projects` и `GET /api/invites/my`. Состав и исходящие приглашения проекта доступны через `GET /api/projects/{id}/members` и `GET /api/projects/{id}/invites`.
- Реестр с серверными фильтрами и страницами по четыре строки доступен через `GET /api/projects/{id}/tickets/page`. Для совместимости обычный маршрут `/tickets` возвращает массив.
- Тикет отправляется через `POST /api/tickets/{id}/submissions`. Решение передаётся в `POST /api/tickets/{id}/submissions/{attempt}/decision`. Карточка возвращает отправки, исходный и канонический дубликат, обсуждение, историю и идентификаторы файлов.
- Изменение ролей и исключение начинаются с `POST /api/projects/{id}/members/{user}/impact`. Клиент показывает ответ и отправляет его `confirmation` с тем же намерением. При изменившихся данных сервер возвращает 409, после чего нужен новый анализ.
- Для повторяемой команды клиент передаёт `Idempotency-Key`. Повтор того же запроса с тем же ключом возвращает прежний результат. Для изменения текущих параметров клиент также передаёт `version` из прочитанного объекта. Для файлов используется массив `files` с объектами `{fileName, content}`, где `content` — Base64.

## Проверка

На отдельной тестовой базе с применёнными миграциями можно запустить проверку ограничений PostgreSQL. Скрипт откатывает тестовые записи после проверки.

~~~powershell
dotnet build back/StudentTracker/StudentTracker.slnx
psql -v ON_ERROR_STOP=1 -d '<имя тестовой БД>' -f back/StudentTracker/verify-schema.sql
~~~
