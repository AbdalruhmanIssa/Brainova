<div align="center">

# 🧠 Brainova — Backend API

### AI-Assisted Brain-Tumor MRI Training Platform for Radiology Students

*Upload an MRI → get an explainable AI prediction → write a structured diagnostic report → receive supervisor feedback in real time.*

[![.NET](https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![ASP.NET Core](https://img.shields.io/badge/ASP.NET%20Core-Web%20API-512BD4?logo=dotnet&logoColor=white)](https://learn.microsoft.com/aspnet/core)
[![EF Core](https://img.shields.io/badge/EF%20Core-SQL%20Server-CC2927?logo=microsoftsqlserver&logoColor=white)](https://learn.microsoft.com/ef/core)
[![SignalR](https://img.shields.io/badge/SignalR-Real--time-0078D4)](https://learn.microsoft.com/aspnet/core/signalr)
[![JWT](https://img.shields.io/badge/Auth-JWT%20%2B%20Cookies-000000?logo=jsonwebtokens&logoColor=white)](https://jwt.io/)
[![Azure](https://img.shields.io/badge/Deployed-Azure%20App%20Service-0078D4?logo=microsoftazure&logoColor=white)](https://azure.microsoft.com/)

**[🌐 Live App](https://brainovaproject.onrender.com/home)** · **[📚 API Docs](https://documenter.getpostman.com/view/42948249/2sBXcHiyt3)** · **[⚡ API (Azure)](https://brainova-backend-grb6egdgg2d8epdw.israelcentral-01.azurewebsites.net)** · **[⚡ API (Mirror)](http://brainova.runasp.net/)** · **[🤖 AI Service Repo](https://github.com/AbdalruhmanIssa/Brainova_AI)**

</div>

> ⚠️ **Medical disclaimer:** Brainova is an educational and decision-support tool for radiology *training* — it is **not** a diagnostic device and never a substitute for a qualified radiologist.

<p align="center">
  <img src="docs/images/demo.gif" alt="Brainova demo: a student uploads a brain MRI, answers the case evaluation questions, submits the report and gets the AI prediction with a Grad-CAM heatmap" width="860">
  <br>
  <em>The student flow: upload an MRI → answer the case evaluation → submit → AI prediction with Grad-CAM heatmap.</em>
</p>

---

## 📖 Table of Contents

- [What is Brainova?](#-what-is-brainova)
- [The Brainova Ecosystem](#-the-brainova-ecosystem)
- [Live Deployments](#-live-deployments)
- [How It Works — The Learning Loop](#-how-it-works--the-learning-loop)
- [System Architecture](#-system-architecture)
- [Key Features](#-key-features)
- [Tech Stack](#-tech-stack)
- [Project Structure (N-Tier)](#-project-structure-n-tier)
- [Roles & Permissions](#-roles--permissions)
- [API Overview](#-api-overview)
- [Authentication & Security](#-authentication--security)
- [Real-Time Notifications](#-real-time-notifications)
- [AI Integration](#-ai-integration)
- [Explain This Result (LLM)](#-explain-this-result-llm)
- [Data Model](#-data-model)
- [Getting Started](#-getting-started)
- [Configuration](#-configuration)
- [Testing & CI/CD](#-testing--cicd)
- [Deployment Notes](#-deployment-notes)
- [Documentation](#-documentation)
- [Team & Credits](#-team--credits)

---

## 🎯 What is Brainova?

**Brainova** is a graduation-project platform that trains radiology students to read brain MRI scans — with an explainable AI model as their sparring partner.

A student uploads a brain MRI, answers a structured diagnostic questionnaire authored by their supervisor, and then runs the case through a deep-learning classifier that predicts one of four classes — **glioma**, **meningioma**, **pituitary**, or **no tumor** — together with a **Grad-CAM heatmap** showing *where* the model looked. The supervisor reviews the student's report side-by-side with the AI's verdict, leaves feedback (delivered instantly via SignalR), and the whole case can be exported as a polished **PDF report**.

This repository is the **backend API** — the system's core. It owns authentication, user & role management, MRI case lifecycle, report questionnaires, feedback, dashboards, notifications, PDF generation, and the bridge to the Python AI microservice.

---

## 🌐 The Brainova Ecosystem

Brainova is split across four repositories, each owning one piece of the system:

| Repository | Role | Stack |
|---|---|---|
| **[Brainova (this repo)](https://github.com/AbdalruhmanIssa/Brainova)** | 🧩 Core backend API — auth, cases, reports, feedback, notifications, PDF | ASP.NET Core Web API (.NET 10), EF Core, SQL Server |
| **[Brainova_AI](https://github.com/AbdalruhmanIssa/Brainova_AI)** | 🤖 AI inference microservice — classification + Grad-CAM explainability | FastAPI, TensorFlow/EfficientNet, Google Cloud Run |
| **[rahafashqar/Brainova](https://github.com/rahafashqar/Brainova)** · **[shathazyadeh/BrainovaProject](https://github.com/shathazyadeh/BrainovaProject)** | 🎨 Frontend — student, supervisor & admin experience | React 19, Vite, MUI, SignalR client |

```
React Frontend  ⇄  ASP.NET Core Backend (this repo)  ⇄  FastAPI AI Service (Google Cloud Run)
                        │
                        ├── SQL Server (EF Core)
                        ├── SignalR hub (/hubs/notifications)
                        └── QuestPDF report engine
```

The frontend **never** talks to the AI service directly — every prediction flows through this backend, which persists results and keeps the case lifecycle consistent.

---

## 🚀 Live Deployments

| Service | URL |
|---|---|
| 🌐 **Frontend (live app)** | <https://brainovaproject.onrender.com/home> |
| ⚡ **Backend API — Azure App Service** | <https://brainova-backend-grb6egdgg2d8epdw.israelcentral-01.azurewebsites.net> |
| ⚡ **Backend API — MonsterASP mirror** | <http://brainova.runasp.net/> |
| 🤖 **AI Service — Cloud Run Service** | <https://brainova-ai-1031567223264.europe-west1.run.app/docs> |

> 📚 **[Full REST API documentation (Postman)](https://documenter.getpostman.com/view/42948249/2sBXcHiyt3)** — request/response examples with ready-to-copy snippets in 20+ languages. In local development the API also self-documents via **OpenAPI + Scalar** at `/scalar`.

---

## 🔄 How It Works — The Learning Loop

```mermaid
sequenceDiagram
    autonumber
    actor S as 🧑‍🎓 Student
    participant API as ASP.NET Backend
    participant AI as 🤖 AI Service (Cloud Run)
    actor SV as 🧑‍⚕️ Supervisor

    S->>API: Upload brain MRI (JPG/PNG)
    API->>API: Store image · case status = Uploaded
    S->>API: Run AI prediction on case
    API->>AI: POST /predict (forward image)
    AI-->>API: label + probabilities + Grad-CAM heatmap
    API->>API: Persist AiResult · status = Predicted
    S->>API: Answer supervisor's questionnaire & submit report
    API->>API: status = ReportSubmitted
    API-->>SV: 🔔 Real-time notification (SignalR)
    SV->>API: Review report vs AI verdict · leave feedback
    API->>API: status = Reviewed
    API-->>S: 🔔 Instant feedback notification (SignalR)
    S->>API: Download full case as PDF (QuestPDF)
```

Every case moves through a strict lifecycle: **`Uploaded → Predicted → ReportSubmitted → Reviewed`** — enforced server-side so students can't skip steps.

<p align="center">
  <img src="docs/images/postman-mri-upload.png" alt="Uploading a brain MRI case via POST /api/Student/MriCases/upload" width="850">
  <br><sub><i>Step 1 — a student uploads an MRI; the case is created with status <code>Uploaded</code>.</i></sub>
</p>

---

## 🏗 System Architecture

The backend follows a clean **3-tier (N-Tier) architecture** with strict downward-only dependencies:

```
┌───────────────────────────────────────────────────────────────┐
│  Brainova.PL — Presentation Layer                             │
│  Controllers (per role/area) · Middleware · Program.cs · DI   │
└──────────────────────────────┬────────────────────────────────┘
                               ▼
┌───────────────────────────────────────────────────────────────┐
│  Brainova.BLL — Business Logic Layer                          │
│  Services · DTOs · Validation · Mapster mapping ·             │
│  SignalR Hub · Custom exceptions · QuestPDF composition       │
└──────────────────────────────┬────────────────────────────────┘
                               ▼
┌───────────────────────────────────────────────────────────────┐
│  Brainova.DAL — Data Access Layer                             │
│  EF Core DbContext · Entities · Repositories + Unit of Work · │
│  Entity configurations · Migrations · Data seeding            │
└───────────────────────────────────────────────────────────────┘
```

Every service is interface-driven (`IXxxService` → `XxxService`) and registered through DI, and data access goes through the **Repository + Unit of Work** pattern — controllers never touch `DbContext`.

---

## ✨ Key Features

- 🧠 **Explainable AI predictions** — 4-class brain-tumor classification with Grad-CAM heatmaps, proxied through the backend for consistency and persistence.
- 💡 **Plain-language explanations** — "explain this result" turns a prediction into a few sentences for the student, written by an optional LLM and checked in code, with a fixed template as the fallback.
- 📝 **Supervisor-authored questionnaires** — supervisors define, edit, and toggle the structured report questions their students must answer per case.
- 🔁 **Full case lifecycle management** — upload, predict, report, review; every transition validated server-side.
- 💬 **Feedback system with read tracking** — supervisors comment on reports; students see unseen counts and can mark feedback seen.
- 🔔 **Real-time notifications** — SignalR hub with per-user and per-role (group) push, JWT-authenticated over WebSockets.
- 📄 **One-click PDF case reports** — QuestPDF composes the MRI, AI verdict, probabilities, student answers, and feedback into a downloadable document.
- 📊 **Role-specific dashboards** — summary statistics tailored to students and supervisors.
- 👥 **Four-tier role hierarchy** — SuperAdmin → Admin → Supervisor → Student, with granular per-endpoint authorization.
- 🔐 **Dual authentication modes** — classic Bearer JWT *and* HttpOnly cookie login with CSRF (antiforgery) protection for browser clients.
- ✉️ **Complete identity flows** — email confirmation, forgot/reset password, admin-provisioned accounts with set-password onboarding.
- 🚫 **User moderation** — block/unblock users, bulk delete, role changes, and lockout protection against brute force.
- 🌱 **Self-bootstrapping** — automatic migrations, role seeding, and initial user seeding on startup.
- ✅ **Tested and shipped by pipeline** — 270+ unit tests run on every push and PR; a GitHub Actions workflow builds, tests and deploys to Azure.

---

## 🛠 Tech Stack

| Concern | Technology |
|---|---|
| Framework | ASP.NET Core Web API on **.NET 10** |
| ORM / Database | **Entity Framework Core 10** + **SQL Server** |
| Identity & Auth | ASP.NET Core Identity · **JWT Bearer** · HttpOnly cookie fallback · Antiforgery (CSRF) |
| Real-time | **SignalR** (WebSockets) |
| Object mapping | **Mapster** |
| PDF generation | **QuestPDF** |
| Image processing | **SixLabors.ImageSharp** |
| API docs | **OpenAPI + Scalar** (dev) |
| Logging | **Serilog** — structured logs, one line per request, console everywhere + rolling file in dev |
| Email | SMTP via `IEmailSender` |
| AI microservice | FastAPI + TensorFlow on **Google Cloud Run** (see [Brainova_AI](https://github.com/AbdalruhmanIssa/Brainova_AI)) |
| LLM explanations *(optional)* | Any **OpenAI-compatible** `/chat/completions` server — Ollama, vLLM, Groq, Gemini |
| Testing | **xUnit** · **Moq** · **MockQueryable** · **FluentAssertions** |
| CI/CD | **GitHub Actions** — build & test, gitleaks secret scan, auto-deploy to Azure on merge to main |
| Hosting | **Azure App Service** + MonsterASP mirror |

---

## 📁 Project Structure (N-Tier)

```
Brainova/
├── Brainova.PL/                  # 🎯 Presentation Layer (API host)
│   ├── Controllers/
│   │   ├── Identity/             #   AuthsController — login, register, tokens
│   │   ├── Admin/                #   User management (Admin/SuperAdmin)
│   │   ├── SuperAdmin/           #   Admin provisioning, role & password control
│   │   ├── Student/              #   Cases, AI results, reports, feedback, dashboard
│   │   ├── Supervisor/           #   Review queue, questions, feedback, students
│   │   ├── AiTumorsController.cs #   AI bridge — open demo Grad-CAM, AI health check
│   │   └── CaseImagesController.cs # Owner/supervisor-only MRI & Grad-CAM images
│   ├── App_Data/                 #   Stored MRI uploads & Grad-CAM images (not in git)
│   └── Program.cs                #   DI, auth pipeline, CORS, SignalR, Serilog, health, seeding
│
├── Brainova.BLL/                 # 🧠 Business Logic Layer
│   ├── Services/                 #   Interface/ + Classes/ — domain services + LLM client
│   ├── Explanation/              #   Facts, prompt, template & validator for "explain this result"
│   ├── Options/                  #   LlmOptions (validated at startup)
│   ├── DTOs/                     #   Auth, User, Request, Response, Realtime, Llm
│   ├── Hubs/                     #   NotificationHub (SignalR)
│   ├── Mapping/                  #   Mapster configuration
│   └── Exceptions/               #   Domain exceptions + global exception middleware
│
├── Brainova.DAL/                 # 🗄 Data Access Layer
│   ├── Data/                     #   AppDbContext, entity Configs, Migrations
│   ├── Models/                   #   Entities: MriCase, AiResult, Report, …
│   ├── Enums/                    #   CaseStatus, ReportQuestionType
│   ├── Repositories/             #   Generic repository + Unit of Work
│   └── Utilites/                 #   SeedData (roles, users, migration on boot)
│
├── Brainova.Tests/               # ✅ Unit tests (xUnit + Moq + FluentAssertions)
│   ├── Services/                 #   One test class per service
│   └── Middleware/               #   Exception middleware tests
│
└── .github/workflows/            # ⚙️ ci.yml · cd.yml · secret-scan.yml
```

---

## 👥 Roles & Permissions

| Role | What they can do |
|---|---|
| 🟣 **SuperAdmin** | Everything Admin can, plus: create Admins, change any user's role, force-change passwords |
| 🔵 **Admin** | Create Supervisors & Students, list/update/block/unblock users, bulk delete |
| 🟢 **Supervisor** | Author & manage report questionnaires, browse students' cases, review submitted reports, give feedback, export PDFs, view dashboard |
| 🟡 **Student** | Upload MRI cases, run AI predictions, answer questionnaires & submit reports, track feedback, export their own PDFs, view dashboard |

Roles and a starter user set are **seeded automatically** on first run.

---

## 📡 API Overview

All endpoints are prefixed with `/api`. Routes are organized by **area** (role).

<p align="center">
  <img src="docs/images/postman-collections.png" alt="Postman collection organized by feature area" width="260">
  <br><sub><i>The Postman collection, grouped by area.</i></sub>
</p>

<details>
<summary><b>🔑 Identity — <code>/api/Identity/Auths</code></b></summary>

| Method | Endpoint | Description |
|---|---|---|
| POST | `/login` | Email/password → JWT access token |
| POST | `/cookie-login` | Login via **HttpOnly Secure cookie** (browser-friendly) |
| POST | `/logout` | Clear auth cookie |
| GET | `/me` | Current authenticated user profile |
| GET | `/csrf-token` | Issue antiforgery (XSRF) token for cookie mode |
| POST | `/register-student` | Student self-registration (email confirmation required) |
| GET | `/confirm-email` | Email confirmation callback |
| POST | `/forgot-password` | Email a 4-digit reset code (same answer whether or not the email is registered) |
| POST | `/reset-password` | Reset password with the emailed code |
| POST | `/set-password` | First-time password for admin-provisioned accounts |

</details>

<details>
<summary><b>👥 User Management — <code>/api/Identity/Users</code> (Admin / SuperAdmin)</b></summary>

| Method | Endpoint | Description |
|---|---|---|
| GET | `/all` | List all users |
| GET | `/{userId}` | Get user by id |
| GET | `/supervisors` | List supervisors |
| POST | `/create-supervisor` | Provision a supervisor account |
| POST | `/create-student` | Provision a student account |
| PUT | `/update/{userId}` | Update user info |
| PATCH | `/block/{userId}` / `/unblock/{userId}` | Moderate access |
| GET | `/isblocked/{userId}` | Check block status |
| DELETE | `/bulk-delete` | Delete multiple users |
| POST | `/create-admin` | 🟣 SuperAdmin: create an Admin |
| PATCH | `/change-password/{userId}` | 🟣 SuperAdmin: force password change |
| PUT | `/change-role` | 🟣 SuperAdmin: reassign a user's role |

</details>

<details>
<summary><b>🧑‍🎓 Student — <code>/api/Student/…</code></b></summary>

| Method | Endpoint | Description |
|---|---|---|
| POST | `/MriCases/upload` | Upload a brain MRI image |
| GET | `/MriCases/my-cases` | List own cases with status |
| POST | `/AIResults/{caseId}/predict` | Run AI prediction on a case |
| POST | `/AIResults/{caseId}/explanation` | Plain-language explanation of the case's prediction ([details](#-explain-this-result-llm)) |
| GET | `/Reports/questions` | Get supervisor's questionnaire |
| POST | `/Reports/submit` | Submit diagnostic report answers |
| GET | `/Reports/{reportId}/pdf` | Download case report as PDF |
| GET | `/Feedbacks` · `/Feedbacks/unseen` | List feedback / unseen only |
| GET | `/Feedbacks/report/{reportId}` | Feedback for a specific report |
| POST | `/Feedbacks/{id}/mark-seen` · `/Feedbacks/mark-all-seen` | Read tracking |
| GET | `/DashboardSummary` | Student dashboard statistics |

</details>

<details>
<summary><b>🧑‍⚕️ Supervisor — <code>/api/Supervisor/…</code></b></summary>

| Method | Endpoint | Description |
|---|---|---|
| GET | `/Students` | List assigned students |
| GET | `/MriCases` | Browse students' MRI cases |
| GET | `/Reports/new` | Queue of newly submitted reports |
| GET | `/Reports/{reportId}/details` | Full report vs AI verdict |
| GET | `/Reports/{reportId}/pdf` | Export report as PDF |
| POST | `/ReportQuestions` | Create questionnaire question |
| GET | `/ReportQuestions` | List own questions |
| PUT | `/ReportQuestions/{id}` | Edit a question |
| PATCH | `/ReportQuestions/{id}/toggle` | Enable/disable a question |
| POST | `/Feedbacks/report/{reportId}` | Give feedback on a report |
| GET / PUT / DELETE | `/Feedbacks…` | Manage own feedback |
| GET | `/DashboardSummary` | Supervisor dashboard statistics |

</details>

<details>
<summary><b>🖼️ Case Images — <code>/api/CaseImages</code></b></summary>

Student or Supervisor. Only the student who owns the case and that student's supervisor can open its images; anyone else gets 404.

| Method | Endpoint | Description |
|---|---|---|
| GET | `/mri/{fileName}` | A case's uploaded MRI scan |
| GET | `/gradcam/{fileName}` | A case's Grad-CAM heatmap |

</details>

<details>
<summary><b>🤖 AI Bridge — <code>/api/AiTumors</code></b></summary>

Open on purpose, so the model can be tried without an account. Not connected to cases.

| Method | Endpoint | Description |
|---|---|---|
| POST | `/gradcam` | Forward an image to the AI service, get prediction + heatmap |
| GET | `/gradcam-image/{fileName}` | Serve a heatmap produced by `/gradcam` (case heatmaps are refused) |
| GET | `/python-health` | Health check of the AI service |
| GET | `/ping` | Backend liveness check |

</details>

Error responses follow one uniform shape across the entire API (enforced by global middleware and a custom model-validation factory):

```json
{ "success": false, "message": "Human-readable error message" }
```

Unexpected errors return `500` with a generic message and a `traceId` — never the exception text or stack trace. The same `traceId` is in the server log next to the full error, so a user's screenshot leads straight to it:

```json
{ "success": false, "message": "Unexpected server error.", "traceId": "0HN8…" }
```

---

## 🔐 Authentication & Security

Brainova supports **two auth modes** side by side:

1. **Bearer JWT** — `POST /login` returns a token; clients send `Authorization: Bearer <token>`.
2. **HttpOnly cookie** — `POST /cookie-login` sets a `Secure`, `HttpOnly` `access_token` cookie. Designed for browser SPAs (immune to XSS token theft) and paired with **antiforgery protection**: the SPA reads the `XSRF-TOKEN` cookie and echoes it back as the `X-XSRF-TOKEN` header.

<p align="center">
  <img src="docs/images/postman-login.png" alt="POST /api/Identity/Auths/login returning a JWT" width="480">
  <br><sub><i><code>POST /login</code> returns a JWT (token blurred).</i></sub>
</p>

<p align="center">
  <img src="docs/images/postman-bearer-auth.png" alt="Calling a Student endpoint with a Bearer token" width="850">
  <br><sub><i>Protected endpoints take the token as <code>Authorization: Bearer {{token}}</code>.</i></sub>
</p>

Additional hardening baked in:

- 🔒 **ASP.NET Core Identity** password policy (length, case, digits), unique emails, and **email confirmation required** before login.
- 🛡 **Lockout** after 5 failed attempts (brute-force protection) plus an application-level `IsBlocked` flag.
- 🔢 **Password-reset brute-force protection** — reset codes expire after 15 minutes, and 5 wrong guesses lock resets for that account for an hour. The limit is per user, not per code, so requesting a fresh code doesn't reset the count.
- 🙈 **No account enumeration** — `/forgot-password` gives the same answer for unknown emails, so it can't be used to find out who is registered.
- 🔑 JWT secrets are **Base64-encoded symmetric keys** with full issuer/audience/lifetime validation and zero clock skew.
- 🌐 **Forwarded-headers middleware** properly configured for TLS-terminating proxies (Render/Azure) — so `Secure` cookies survive, including on iOS Safari.
- 🍪 Auth and XSRF cookies are `SameSite=None; Secure` in production and `SameSite=Lax` in Development, where the API runs on plain HTTP and browsers would drop a non-secure `SameSite=None` cookie.
- 🖼 **Case images are private** — an MRI or Grad-CAM image is served only to the student who owns the case and that student's supervisor.
- 📝 **Auth events are logged** (logins, failed logins, lockouts, resets) without passwords or codes.
- 📶 SignalR connections authenticate via `?access_token=` query string (WebSocket upgrade can't carry headers), scoped to `/hubs` paths only.

---

## 🔔 Real-Time Notifications

A single SignalR hub at **`/hubs/notifications`** powers instant updates:

- **Per-user push** — a custom `IUserIdProvider` maps the JWT `Id` claim to the SignalR user, so the server can target `Clients.User(userId)` (e.g., "your report got feedback").
- **Per-role broadcast** — on connect, each connection joins `role:{RoleName}` groups derived from its JWT role claims, enabling broadcasts like "notify all admins".
- The client only listens — all pushes originate server-side from `NotificationService`, keeping the hub surface minimal and secure.

---

## 🤖 AI Integration

The backend talks to the [Brainova_AI](https://github.com/AbdalruhmanIssa/Brainova_AI) microservice (FastAPI + TensorFlow EfficientNet on Google Cloud Run) through a named `HttpClient` with a 5-minute timeout (cold starts + heavy inference):

1. Student triggers a prediction on an uploaded case.
2. Backend forwards the MRI to the AI service's `/predict` endpoint.
3. AI service validates the image *is actually a brain MRI*, classifies it (**glioma / meningioma / pituitary / no tumor**), and generates a **Grad-CAM heatmap** highlighting the decision-driving region.
4. Backend persists the label, per-class probabilities (JSON), and heatmap image as an `AiResult` bound 1-to-1 with the case.

<p align="center">
  <img src="docs/images/postman-gradcam.png" alt="Grad-CAM heatmap next to the prediction response" width="900">
  <br><sub><i>A real prediction: the model classifies the MRI as <b>meningioma</b> and the Grad-CAM heatmap (left) shows the region that drove the decision.</i></sub>
</p>

<table>
  <tr>
    <td width="50%"><img src="docs/images/app-mri.png" alt="The live app showing the uploaded coronal brain MRI next to a meningioma prediction and its explanation"></td>
    <td width="50%"><img src="docs/images/app-gradcam.png" alt="The same case with the Grad-CAM heatmap overlaid, the hot region sitting on the tumor"></td>
  </tr>
  <tr>
    <td align="center"><sub><i>The case in the live app: the uploaded MRI…</i></sub></td>
    <td align="center"><sub><i>…and the Grad-CAM overlay, with the hot region on the tumor.</i></sub></td>
  </tr>
</table>

All inference happens in the AI service; the backend ships no ML runtime of its own.

> Model training lives in the AI repo: trained on the [Kaggle Brain Tumor MRI Dataset](https://www.kaggle.com/datasets/masoudnickparvar/brain-tumor-mri-dataset) with brain-region cropping, 240×240 input, transfer learning, and test-time augmentation.

---

## 💡 Explain This Result (LLM)

`POST /api/Student/AIResults/{caseId}/explanation` turns a saved prediction into a few plain sentences a student can read. It explains the classifier's output — it never changes or second-guesses it.

```json
{
  "explanation": "The model predicted meningioma with 94% confidence. … This is a high-confidence result, but a score is not proof, so still check the scan yourself. AI-assisted result for learning; not a medical diagnosis.",
  "source": "llm",
  "model": "qwen3:4b"
}
```

<p align="center">
  <img src="docs/images/postman-explanation.png" alt="POST /explanation returning a template answer with source template and model null" width="850">
  <br><sub><i>With the LLM off (or rejected), the answer comes from the fixed template: <code>"source": "template"</code>, <code>"model": null</code>.</i></sub>
</p>

```
cached answer? ──yes──► return it
      │ no
LLM enabled? ──no──► fixed template
      │ yes
LLM writes a one-line summary ──► validator checks it in code ──fail──► fixed template
      │ pass
summary + confidence note + disclaimer ──► saved on the AiResult ──► returned
```

<p align="center">
  <img src="docs/images/explanation-llm.png" alt="Frontend showing a pituitary prediction at 63.83% with an LLM-written explanation and a moderate-confidence note" width="850">
  <br><sub><i>An LLM answer in the app (gpt-oss-20b): the summary uses the real numbers, and code adds the moderate-confidence note and the disclaimer.</i></sub>
</p>

<p align="center">
  <img src="docs/images/explanation-template.png" alt="Frontend showing a meningioma prediction at 55.93% with the standard template explanation and a low-confidence note" width="850">
  <br><sub><i>The template fallback: same structure, no LLM. A 56% result gets the low-confidence note, which asks the student to compare both classes.</i></sub>
</p>

**The LLM is never trusted.** It only writes the summary, and the answer is shown only if it passes every check in `ExplanationValidator`:

- it is the expected JSON (`{ "summary": "…" }`), under 400 characters, and names the predicted class;
- every number in it is one of the real probabilities (or the class count) — no invented figures;
- it never says `100%` or `0%`, since a classifier score is never certainty;
- it uses no treatment, prognosis, diagnosis, or location wording (the model has no location data);
- any confidence word it uses (`high` / `moderate` / `low`) matches the real level, computed in code (≥ 90% high, ≥ 60% moderate).

The **confidence note** (a per-level study tip) and the **disclaimer** are always added by code, never by the model. Anything that goes wrong — LLM off, timeout, bad JSON, a failed check — falls back to the **fixed template**, which says the same things with no LLM at all. Only LLM answers are cached on the `AiResult` (text, source, model); template answers aren't, so a later LLM run can still fill them in.

**Any OpenAI-compatible server works** — switching provider is a config change only. The LLM is **off by default**; see [Configuration](#llm-explanations-optional) to turn it on.

---

## 🗃 Data Model

Core entities:

```
ApplicationUser (Identity) ──< MriCase ──1 AiResult
        │                        │
        │                        └──1 Report ──< ReportAnswer >── ReportQuestion
        │                                │
        └── Supervisor ◄── authored ─────┴──< Feedback
```

| Entity | Purpose |
|---|---|
| `ApplicationUser` | Identity user extended with domain fields (supervisor↔student assignment, block flag, password-reset code + attempt limit) |
| `MriCase` | An uploaded MRI + lifecycle status (`Uploaded → Predicted → ReportSubmitted → Reviewed`) |
| `AiResult` | AI verdict: predicted label, probabilities JSON, Grad-CAM file, cached LLM explanation — unique per case |
| `Report` / `ReportAnswer` | Student's structured diagnostic submission |
| `ReportQuestion` | Supervisor-authored questionnaire item (typed via `ReportQuestionType`, toggleable) |
| `Feedback` | Supervisor's comments on a report, with seen/unseen tracking |



---

## 🏁 Getting Started

### Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- SQL Server (LocalDB, Express, or full instance)
- *(Optional)* Access to the AI service — the public Cloud Run instance is preconfigured

### Run locally

```bash
# 1. Clone
git clone https://github.com/AbdalruhmanIssa/Brainova.git
cd Brainova

# 2. Configure  (see Configuration section below)
#    Secrets are NOT in appsettings.json - store them with user-secrets
cd Brainova.PL
dotnet user-secrets set "ConnectionStrings:Default" "<your SQL Server connection string>"
dotnet user-secrets set "jwtOptions:SecretKey"      "$(openssl rand -base64 32)"
dotnet user-secrets set "Smtp:User"                 "<gmail address>"
dotnet user-secrets set "Smtp:AppPassword"          "<gmail app password>"
dotnet user-secrets set "Smtp:From"                 "Brainova <gmail address>"
cd ..

# 3. Run — migrations, roles, and starter users are seeded automatically
dotnet run --project Brainova.PL
```

On first launch the app **migrates the database and seeds roles + demo users** by itself — no manual `dotnet ef database update` needed.

In development, interactive API docs are available at **`/scalar`** (Scalar UI over OpenAPI).

### Run the tests

```bash
dotnet test
```

### Solution layout

Open `Brainova.slnx` in Visual Studio 2026 / Rider — four projects: `Brainova.PL` (startup), `Brainova.BLL`, `Brainova.DAL`, and `Brainova.Tests`.

---

## ⚙️ Configuration

**No secret is ever committed.** `appsettings.json` is tracked in git and ships with the
secret values left empty — it documents the shape, nothing more. Real values come from the
ASP.NET configuration provider chain, which resolves in this order (last one wins):

```
appsettings.json  →  appsettings.{Environment}.json  →  user-secrets (Development only)  →  environment variables
```

The app **fails fast at startup** with a message naming the missing key if the connection
string or the JWT key is absent, rather than dying later with a null reference.

### Local development — `dotnet user-secrets`

Secrets live outside the repository entirely, in your user profile, so they cannot be
committed by accident.

```bash
cd Brainova.PL
dotnet user-secrets set "ConnectionStrings:Default" "Server=...;Database=...;User Id=...;Password=...;Encrypt=True;"
dotnet user-secrets set "jwtOptions:SecretKey"      "$(openssl rand -base64 32)"
dotnet user-secrets set "Smtp:User"                 "you@gmail.com"
dotnet user-secrets set "Smtp:AppPassword"          "<16-char Gmail app password>"
dotnet user-secrets set "Smtp:From"                 "Brainova <you@gmail.com>"

dotnet user-secrets list   # verify
```

### Production — environment variables

Nested keys use a double underscore as the separator:

| Setting | Environment variable | Description |
|---|---|---|
| `ConnectionStrings:Default` | `DB_CONNECTION_STRING` *or* `ConnectionStrings__Default` | SQL Server connection string. **Required** |
| `jwtOptions:SecretKey` | `jwtOptions__SecretKey` | **Base64-encoded** 32-byte symmetric signing key. **Required** — generate with `openssl rand -base64 32` |
| `jwtOptions:Issuer` / `Audience` | `jwtOptions__Issuer` / `jwtOptions__Audience` | Token issuer/audience validation. Defaults ship in `appsettings.json` |
| `jwtOptions:DurationInMinutes` | `jwtOptions__DurationInMinutes` | Access-token lifetime in minutes (default 60) |
| `Smtp:Host` / `Port` / `EnableSsl` | `Smtp__Host` / `Smtp__Port` / `Smtp__EnableSsl` | Mail transport. Gmail defaults ship in `appsettings.json` |
| `Smtp:User` / `AppPassword` / `From` | `Smtp__User` / `Smtp__AppPassword` / `Smtp__From` | Credentials and sender for identity emails. **Required** for email confirmation and password reset |
| `Llm:Enabled` / `BaseUrl` / `Model` | `Llm__Enabled` / `Llm__BaseUrl` / `Llm__Model` | Optional LLM explanations — see below. Off by default |
| `Llm:ApiKey` | `Llm__ApiKey` | Hosted LLM providers only (Groq, Gemini). Never in a tracked file |
| *(hosting)* | `PORT` | Listen port for PaaS platforms (defaults to 8080) |

Set these in **Azure App Service → Configuration → Application settings**, or the equivalent
environment panel on your host.

> A [gitleaks](https://github.com/gitleaks/gitleaks) GitHub Action scans every push and pull
> request, so a secret committed by mistake fails the build.

### LLM explanations (optional)

Off by default — every explanation is then the fixed template, and nothing else is needed. To turn it on, point the `Llm` section at any OpenAI-compatible server (`BaseUrl` up to and including `/v1`). A bad config (`Enabled` with no URL or model) **fails at startup**.

| Setting | Default | Notes |
|---|---|---|
| `Enabled` | `false` | Off = template answers only |
| `BaseUrl` / `Model` | — | Required when enabled |
| `ApiKey` | — | Hosted providers only; user-secrets or env var |
| `Temperature` / `MaxTokens` | `0.2` / `200` | |
| `TimeoutSeconds` | `20` | Slower than this → template answer (max 120) |
| `JsonMode` | `JsonSchema` | `JsonSchema`, `JsonObject` or `None`, depending on what the server supports |
| `ReasoningEffort` | — | Ollama + Qwen3: `none` turns "thinking" off so it doesn't eat the token cap |
| `DisableThinking` | `false` | vLLM + Qwen3: sends `enable_thinking=false` |

`appsettings.Development.json` is preset for local **Ollama + Qwen3 4B**, so locally it only needs switching on:

```bash
ollama pull qwen3:4b
cd Brainova.PL
dotnet user-secrets set "Llm:Enabled" "true"
```

For **vLLM**: `BaseUrl` `http://localhost:8000/v1`, `Model` `Qwen/Qwen3-4B-AWQ`, `ReasoningEffort` empty, `DisableThinking` `true`.

### Logging

Logging goes through **Serilog**, configured by the `Serilog` section of `appsettings.json`:

- **Console** in every environment.
- **Azure (Production)**: a daily file in `D:\home\LogFiles\Application\` (`appsettings.Production.json`),
  because Windows App Service does not capture console output. Turn on **App Service logs → Application
  logging (Filesystem)** to see it in **Log stream**; the files are also downloadable from Kudu.
- **Rolling file** in Development only: `Brainova.PL/logs/brainova-YYYYMMDD.log`, last 7 days kept.
- **One line per HTTP request** with method, path, status code, duration, client IP and user id.
- Framework noise (`Microsoft.AspNetCore`, EF Core) is held at `Warning`; Development shows SQL.

Raise or lower any level without a redeploy by adding an app setting, e.g.
`Serilog__MinimumLevel__Default=Debug` or `Serilog__MinimumLevel__Override__Microsoft.EntityFrameworkCore=Information`.


---

## ✅ Testing & CI/CD

**Tests** — `Brainova.Tests` holds 270+ unit tests (xUnit, Moq, MockQueryable, FluentAssertions) covering every service, the LLM client, and the exception middleware. Run them with `dotnet test`.

**GitHub Actions** (`.github/workflows/`, with a walkthrough in its `README.md`):

| Workflow | Runs on | What it does |
|---|---|---|
| `ci.yml` | every push to `develop`/`main`, every PR | `dotnet restore → build → test` |
| `secret-scan.yml` | every push and PR | [gitleaks](https://github.com/gitleaks/gitleaks) — fails the build if a secret is committed |
| `cd.yml` | every merge to \main` (docs-only skipped), or by hand` | build, test, publish for `win-x86`, take the app offline, deploy to Azure App Service, bring it back |

`main` is protected: it only takes pull requests whose checks pass.

<p align="center">
  <img src="docs/images/github-actions.png" alt="GitHub Actions run list with passing ci, secret-scan and deploy runs" width="850">
  <br><sub><i>Every push runs <code>ci</code> and <code>secret-scan</code>; <code>deploy</code> is started by hand on <code>main</code>.</i></sub>
</p>

---

## ☁️ Deployment Notes

The API is deployed on **Azure App Service** (primary, via the `cd.yml` workflow) with a **MonsterASP** mirror, and is proxy-aware by design:

- **Forwarded headers first** — `X-Forwarded-Proto/For/Host` are honored before anything else in the pipeline, so the app knows it's behind HTTPS even though the platform proxy forwards plain HTTP.
- **No in-app HTTPS redirection** — TLS is terminated at the platform proxy; redirecting inside the app breaks `SameSite=None` cookies on iOS Safari.
- **Dynamic port binding** — respects the `PORT` env var (Render/Azure/Docker convention) outside development.
- **CORS with credentials** — configured to allow the SPA origin while permitting cookies and SignalR WebSockets (`AllowCredentials` + origin callback).
- **Zero locked-file deploys** — the deploy drops an `app_offline.htm` first so IIS releases the app's DLLs, then removes it once the new build is in place. It publishes for `win-x86` only, to fit the Free plan's temp disk.
- **Health checks** — two anonymous endpoints that return `Healthy` (200) or `Unhealthy` (503) and nothing else:

  | Endpoint | Checks | Use it for |
  |---|---|---|
  | `GET /health/live` | nothing — the process is up | Azure App Service → **Health check** path (Basic tier or higher) |
  | `GET /health/ready` | also connects to SQL Server | post-deploy smoke test; "is the whole API usable?" |

  Successful health probes are not written to the request log, so a probe every minute doesn't bury real traffic.

---

## 📚 Documentation

- 📖 **[REST API Documentation (Postman)](https://documenter.getpostman.com/view/42948249/2sBXcHiyt3)** — every endpoint with example requests, responses, and code snippets, pre-wired to the live Azure API.
- 🤖 [AI service deep-dive](https://github.com/AbdalruhmanIssa/Brainova_AI) — model training, Grad-CAM implementation, and deployment.

---

## 👨‍💻 Team & Credits

Brainova was built as a **graduation project** by the Brainova team:

| Area | Repo / Owner |
|---|---|
| Backend, AI service & API docs | [@AbdalruhmanIssa](https://github.com/AbdalruhmanIssa) — [Brainova](https://github.com/AbdalruhmanIssa/Brainova) · [Brainova_AI](https://github.com/AbdalruhmanIssa/Brainova_AI) · [API Documentation](https://documenter.getpostman.com/view/42948249/2sBXcHiyt3) |
| Backend & AI service | [@taima97](https://github.com/taima97) |
| Frontend | [@rahafashqar](https://github.com/rahafashqar) — [Brainova](https://github.com/rahafashqar/Brainova) · [@shathazyadeh](https://github.com/shathazyadeh) — [BrainovaProject](https://github.com/shathazyadeh/BrainovaProject) |

Dataset credit: Masoud Nickparvar — [Brain Tumor MRI Dataset](https://www.kaggle.com/datasets/masoudnickparvar/brain-tumor-mri-dataset) (Kaggle).

---

<div align="center">

**🧠 Brainova — where radiology students and explainable AI learn from each other.**

*If this project helps you, consider giving it a ⭐*

</div>
