# Site de Reservas

Site simples para reservar recursos (salas, portáteis, projetores…) por períodos de qualquer duração, ao minuto.

- **Backend:** ASP.NET Core Minimal API (.NET 10), Entity Framework Core 10 e SQLite — pasta `backend/`
- **Frontend:** React 19 + Vite + React Router — pasta `frontend/`
- **Testes:** xUnit — pasta `backend.Tests/`

## Funcionalidades

- Login com nome de utilizador e PIN de 4 dígitos. Só os nomes da lista `Auth:AllowedUsernames` podem criar conta: no primeiro login desses nomes a conta é criada e o PIN fica definido (as contas que já existem continuam a funcionar). Após 5 PINs errados a conta fica bloqueada; cada bloqueio seguido dura o dobro do anterior (5, 10, 20, 40 min), até ao máximo de 1 hora.
  - **Limites conhecidos (aceites):** o bloqueio é por conta, não por computador, por isso quem souber um nome pode bloquear essa conta de propósito (cada bloqueio dura até 1 hora, mas pode ser repetido sempre que acaba, enquanto essa pessoa continuar a tentar); e a resposta "Conta bloqueada" (423) revela que o nome existe. Num site interno o risco é baixo e protege o PIN de 4 dígitos contra tentativas em série. Se o site ficar público, rever (ex.: bloqueio por nome + IP ou login com conta Microsoft/Google).
- Logout no servidor: depois de sair, o cookie antigo deixa de servir (mesmo que alguém o tenha copiado), em todos os dispositivos.
- Lista de recursos reserváveis, cada um com uma capacidade (número de unidades).
- Disponibilidade por dia (das 08:00 às 20:00, hora de Lisboa), com os períodos ocupados e o número de unidades livres em cada um.
- Reservas com início e fim ao minuto (por exemplo 09:10–10:47), entre 15 minutos e 4 horas, dentro do horário de um só dia. Em nenhum instante é possível reservar mais unidades do que as que existem.
- Página "As minhas reservas", com as reservas futuras, o histórico e a opção de cancelar.

## Pré-requisitos

| Ferramenta | Versão | Verificar |
|---|---|---|
| [.NET SDK](https://dotnet.microsoft.com/download) | 10.x | `dotnet --list-sdks` |
| [Node.js](https://nodejs.org) | 20.19+ (LTS recomendado) | `node --version` |

> Depois de instalar o Node.js, fecha **todas** as janelas do VS Code (ou do terminal) e volta a abrir, para o terminal reconhecer o `npm`.

## Arranque

São precisos **dois terminais**, um para o backend e outro para o frontend.

### 1. Backend (API)

```powershell
cd backend
dotnet run
```

Espera até aparecer `Now listening on: http://localhost:5253`. No primeiro arranque, a base de dados `backend/reservas.db` é criada automaticamente (as migrações são aplicadas) e recebe 5 recursos de exemplo.

> O backend é só uma API. Abrir http://localhost:5253 no browser mostra um erro **404 Not Found** em JSON, o que é normal.

### 2. Frontend

```powershell
cd frontend
npm.cmd install      # só da primeira vez
npm.cmd run dev
```

Abre **http://localhost:5173** no browser. Para parar qualquer um dos servidores, carrega em **Ctrl+C** no terminal respetivo.

> **Porquê `npm.cmd`?** No Windows, o PowerShell bloqueia por omissão scripts como o `npm.ps1` (erro "running scripts is disabled on this system"). O `npm.cmd` contorna isso sem alterar nada no sistema. Em alternativa, corre uma vez `Set-ExecutionPolicy -Scope CurrentUser -ExecutionPolicy RemoteSigned`, e a partir daí podes usar `npm` diretamente.

O Vite reencaminha os pedidos `/api/...` para o backend (proxy em `frontend/vite.config.js`), por isso o backend tem de estar a correr.

## Testes

Na raiz do projeto:

```powershell
dotnet test Reservas.slnx
```

Para testar a API à mão, há pedidos de exemplo em `backend/Reservas.Api.http` (extensão REST Client do VS Code, Visual Studio ou Rider).

Verificações do frontend:

```powershell
cd frontend
npm.cmd run lint
npm.cmd run build
```

## Formatação do código

- **Frontend:** Prettier, com as regras em `frontend/.prettierrc.json` (sem `;`, aspas simples, 2 espaços). Para formatar tudo: `cd frontend; npm.cmd run format`.
- **Backend:** `dotnet format whitespace`, com as regras em `.editorconfig` (4 espaços, fins de linha LF).
- No Claude Code, o hook em `.claude/settings.json` (script `.claude/hooks/formatar.ps1`) formata automaticamente cada ficheiro `.cs`, `.js`, `.jsx` ou `.css` depois de o Claude o alterar. As migrações não são tocadas.

## Configuração

As regras de reserva estão em `backend/appsettings.json`, na secção `Booking`:

| Chave | Por omissão | Significado |
|---|---|---|
| `OpenTime` / `CloseTime` | `08:00` / `20:00` | Horário (hora local); cada reserva tem de ficar dentro do horário de um só dia |
| `TimeZone` | `Europe/Lisbon` | Fuso horário do horário (tem de existir no sistema) |
| `MinDurationMinutes` | `15` | Duração mínima de uma reserva, em minutos |
| `MaxDurationMinutes` | `240` | Duração máxima de uma reserva, em minutos (não pode exceder o horário do dia) |
| `MaxDaysAhead` | `30` | Antecedência máxima, em dias |
| `MaxActiveReservationsPerUser` | `5` | Reservas futuras por utilizador |

As regras do login e da sessão estão na secção `Auth`:

| Chave | Por omissão | Significado |
|---|---|---|
| `AllowedUsernames` | `[]` | Nomes que podem **criar conta** no primeiro login (ex.: `["ana", "rui"]`; ignora maiúsculas e espaços). Com a lista vazia ninguém novo se regista, mas as contas existentes continuam a entrar |
| `MaxFailedPinAttempts` | `5` | PINs errados seguidos que bloqueiam a conta |
| `LockoutBaseMinutes` | `5` | Duração do primeiro bloqueio; cada bloqueio seguido dura o dobro. O contador só volta a zero com um login correto |
| `LockoutMaxMinutes` | `60` | Duração máxima de um bloqueio (no máximo `10080`, ou seja 7 dias; acima disso o backend não arranca) |
| `SessionHours` | `12` | Validade do cookie de sessão (renova-se enquanto o site é usado) |
| `LoginRateLimitEnabled` | `true` | Liga o limite de pedidos de login por IP |
| `LoginRateLimitPermits` / `LoginRateLimitWindowSeconds` | `10` / `60` | Pedidos de login permitidos por IP em cada janela |

> **Antes de reiniciar o backend com estas regras**, se precisares de criar uma conta nova, põe o nome em `AllowedUsernames`. Quem já tem conta não precisa.

O início e o fim de uma reserva são indicados ao minuto (sem segundos). O frontend lê `MinDurationMinutes`, `MaxDurationMinutes` e `MaxDaysAhead` do endpoint `/api/resources/{id}/availability`, por isso não é preciso alterar nada no frontend quando mudas estes valores.

Os recursos são definidos em `backend/Data/SeedData.cs`. Em cada arranque, o backend cria os que ainda não existem na base de dados (compara pelo nome). Para acrescentar um recurso, junta-o à lista e reinicia o backend. Os recursos que já existem não são alterados pelo seed, por isso mudanças feitas diretamente na base de dados mantêm-se. Atenção: se mudares o nome de um recurso na base de dados (ou o apagares), o seed volta a criá-lo com o nome original no arranque seguinte; para o evitar, muda também o nome em `SeedData.cs`.

## Base de dados

- **Recomeçar do zero:** para o backend, apaga `backend/reservas.db` e volta a correr `dotnet run`.
- **Cópias de segurança:** a base de dados usa o modo WAL do SQLite: as alterações recentes podem estar ainda no ficheiro `reservas.db-wal`, ao lado do `reservas.db`. Por isso:
  - **Fazer uma cópia:** para o backend (Ctrl+C) e copia `backend/reservas.db` para `backend/backups/` (por exemplo `reservas.backup-AAAAMMDD-HHMMSS.db`). Ao parar, o backend normalmente junta o `-wal` ao `.db`; se depois disso o `reservas.db-wal` ainda existir e não estiver vazio, copia-o também, com o mesmo nome da cópia acabado em `-wal`. Os ficheiros `.db` e a pasta `backups/` não vão para o git, por isso as cópias ficam só no PC.
  - **Repor uma cópia:** para o backend, apaga `reservas.db-wal` e `reservas.db-shm` (se existirem), substitui `reservas.db` pela cópia e volta a arrancar. Se o `-wal` antigo ficasse, o SQLite aplicava-o por cima da cópia e os dados podiam ficar errados.
- **Alterar os modelos:** cria uma nova migração na raiz do projeto (a ferramenta `dotnet-ef` está em `dotnet-tools.json`):

  ```powershell
  dotnet tool restore
  dotnet ef migrations add NomeDaMigracao --project backend
  ```

## API

Todos os endpoints, exceto o login, exigem sessão (cookie `reservas.auth`). Os erros são devolvidos em formato ProblemDetails (`application/problem+json`). As datas vão e vêm em UTC (ISO 8601).

| Método | Rota | Descrição |
|---|---|---|
| POST | `/api/auth/login` | `{ username, pin }` — entra (ou cria a conta, se o nome estiver em `AllowedUsernames`). 200, 400, 401, 409, 423 ou 429 (ver abaixo) |
| POST | `/api/auth/logout` | Termina a sessão no servidor (todas as sessões do utilizador) — 204 |
| GET | `/api/auth/me` | Utilizador atual |
| GET | `/api/resources` | Lista de recursos |
| GET | `/api/resources/{id}` | Detalhe de um recurso |
| GET | `/api/resources/{id}/availability?date=YYYY-MM-DD` | Horário do dia em UTC, limites de duração, períodos ocupados (`busy`) e as minhas reservas do dia (`mine`) |
| POST | `/api/reservations` | `{ resourceId, start, end }` ao minuto — 201, 400, 404 ou 409 (sem vagas, com `conflicts`) |
| GET | `/api/reservations/mine[?includePast=true]` | As minhas reservas |
| DELETE | `/api/reservations/{id}` | Cancela uma reserva própria que ainda não começou — 204, 400 (já começou) ou 404 (não existe, já cancelada ou de outra pessoa: a resposta é igual nos três casos) |

Respostas de erro do login:

| Status | `title` | `detail` | Quando |
|---|---|---|---|
| 401 | `Credenciais inválidas` | `Nome de utilizador ou PIN incorretos.` | PIN errado **ou** nome sem conta e fora de `AllowedUsernames`. A resposta é igual nos dois casos, para não revelar que nomes existem |
| 423 | `Conta bloqueada` | `Demasiadas tentativas falhadas. Tenta novamente daqui a N minuto(s).` | Conta bloqueada; cabeçalho `Retry-After` com os segundos que faltam |
| 429 | `Demasiados pedidos` | `Demasiadas tentativas. Tenta novamente daqui a pouco.` | Demasiados pedidos de login do mesmo IP; cabeçalho `Retry-After` em segundos com a duração da janela inteira (`LoginRateLimitWindowSeconds`), não o tempo que falta: é um máximo, a janela pode abrir antes |

Depois do logout, ou de uma sessão inválida, os endpoints autenticados respondem 401 `Não autenticado`. O cookie guarda um carimbo aleatório da sessão (`SessionStamp` do utilizador), verificado em cada pedido: o logout troca-o por outro (o que termina todas as sessões do utilizador) e, se a base de dados for apagada e recriada, os cookies antigos deixam de valer, mesmo que um utilizador novo fique com o mesmo id.

No frontend, um 401 em qualquer pedido fora do login (sessão expirada, ou logout feito noutro separador ou dispositivo) leva de volta ao ecrã de login com o aviso "A sessão terminou. Entra novamente."; depois de entrar, volta à página onde estava.

## Estrutura

```
site-reservas/
├── backend/            API: Program.cs, Models/, Data/, Services/, Endpoints/, Dtos/, Migrations/
├── backend.Tests/      Testes xUnit (horário, durações, capacidade, disponibilidade, cancelamento, erros HTTP)
├── frontend/           React: src/pages/, src/components/, src/api/, src/context/, src/utils/
├── Reservas.slnx       Solução .NET (backend + testes)
└── dotnet-tools.json   Ferramenta local dotnet-ef
```

## Problemas comuns

| Sintoma | Causa e solução |
|---|---|
| `npm : The term 'npm' is not recognized…` | O terminal foi aberto antes de instalares o Node.js. Fecha e volta a abrir o VS Code. |
| `npm.ps1 cannot be loaded because running scripts is disabled…` | Política de execução do PowerShell. Usa `npm.cmd` (ver [Frontend](#2-frontend)). |
| `dotnet run` falha com "address already in use" ou "file is being used by another process" | Já há um backend a correr. Para-o (Ctrl+C no terminal onde está, ou `Get-Process Reservas.Api \| Stop-Process`) e volta a correr. |
| http://localhost:5253 mostra `404 Not Found` | Normal: o backend é só uma API. O site está em http://localhost:5173. |
| O frontend mostra "Não foi possível contactar o servidor." | O backend não está a correr em http://localhost:5253. |
| O Vite abre na porta 5174 em vez de 5173 | Já há outro `npm run dev` a correr. Fecha-o. |
| O login de um nome novo dá sempre `401 Credenciais inválidas` | O nome não está em `Auth:AllowedUsernames`. Junta-o à lista em `backend/appsettings.json` e reinicia o backend. |
| A API responde `400 Pedido inválido` ("Um dos parâmetros do pedido é inválido ou está em falta.") | O pedido está mal formado: um parâmetro com valor ilegível (ex.: `includePast=true:` ou `date=abc`), um parâmetro obrigatório em falta ou JSON inválido no corpo. Corrige o URL ou o corpo do pedido. |
