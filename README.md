<div align="center">

# Amigo Não Se Compra 🐾

**Conectando instituições comprometidas com apoiadores da causa animal**

![Build Status](https://img.shields.io/github/actions/workflow/status/mayyzenacs/amigo_nao_se_compra/deploy.yaml?label=deploy&logo=github&style=flat-square)
![.NET](https://img.shields.io/badge/.NET-10-blue?logo=.net&style=flat-square)
![React](https://img.shields.io/badge/React-19-61DAFB?logo=react&style=flat-square)
![Docker](https://img.shields.io/badge/Docker-Containerized-2496ED?logo=docker&style=flat-square)
![Nginx](https://img.shields.io/badge/Nginx-Proxy-green?logo=nginx&style=flat-square)

[visite o site](https://amigonaosecompra.mayradev.dev/)

</div>

Uma plataforma dedicada a conectar protetores e ONGs de animais a pessoas que buscam adotar e doar, combatendo o comércio irresponsável e promovendo a adoção consciente.

Esta plataforma foi desenvolvida para o projeto de extensão universitário de Engenharia de Software.

## Stack Tecnológica

### Backend

- **.NET 10:** MinimalAPI completa com autentificação JWT.
- **Entity Framework Core:** ORM com migrations.
- **SQLite:** Banco de dados leve e compacto escolhido pelo desafio inicial de subir o site em uma VPS de apenas 512MB de ram.

### Frontend

- **React 19, Typescript, Tailwind CSS**

### Infraestrutura & DevOps

- **Docker Compose:** Multi-stage integrando os serviços.
- **Nginx:** Proxy reverso e servidor web apoiado por um Nginx Master container na VPS.
- **GitHub Actions:** Pipeline de CI/CD automatizado.
- **Cloudflare:** Camada de segurança e aceleração (DNS, Proxy e Web Analytics).

## Testes Automatizados e Cobertura

O projeto conta com uma suíte de **79 testes automatizados** (unitários e de integração dos endpoints Minimal API) em `AmigoNcompra.Tests`, utilizando a arquitetura moderna do **.NET 10** com **Microsoft.Testing.Platform (MTP)**.

### Ferramentas Utilizadas

- **.NET 10 (LTS) + Microsoft.Testing.Platform (MTP):** Runner nativo habilitado via `global.json`, substituindo o legado VSTest para execução direta e coleta nativa de cobertura.
- **NUnit 5 (`5.0.0`) + NUnit3TestAdapter (`6.3.1`) + NUnit.Analyzers (`4.15.0`):** Framework de testes unitários e de integração com analisadores Roslyn para boas práticas.
- **Microsoft.AspNetCore.Mvc.Testing (`10.0.15`):** `WebApplicationFactory` para testes de integração de ponta a ponta dos endpoints, autenticação JWT, CORS, cache e rate limiting com banco SQLite temporário isolado.
- **NSubstitute (`6.2.0`):** Biblioteca de mocks para isolar dependências externas como `IHttpClientFactory` (Webhook do Discord) e upload de imagens (Cloudinary).
- **Microsoft.Testing.Extensions.CodeCoverage (`18.12.0`) + ReportGenerator (`5.5.1`):** Coleta de cobertura no formato Cobertura e geração de relatórios HTML/texto (excluindo arquivos auto-gerados de `Migrations/` e `obj/`).

### Resumo da Cobertura

- **Testes executados:** 79 aprovados (0 falhas, 0 ignorados)
- **Cobertura de linhas:** **95,1%** (550 de 578 linhas cobríveis)
- **Cobertura de branches:** **89%** (130 de 146 branches)
- **Cobertura de métodos:** **100%** (37 de 37 métodos)
- **100% de cobertura** em `AppDbContext`, `AuthEndpoints`, `OngEndpoints`, `PetEndpoints`, `Utils` (`Extensions`, `NormalizeCity`, `TokenService`), `Models` e `DTOs` (`Program.cs` em **71,1%**).

![Relatório de Cobertura de Testes](docs/coverage-report.png)

### Como Executar

```bash
# Rodar toda a suíte de testes
dotnet test --project AmigoNcompra.Tests/AmigoNcompra.Tests.csproj

# Rodar os testes e gerar arquivo de cobertura Cobertura
dotnet test --project AmigoNcompra.Tests/AmigoNcompra.Tests.csproj --coverage --coverage-output-format cobertura --coverage-output coverage.cobertura.xml
```
