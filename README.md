<div align="center">

# ⚡ CI Lean Six Sigma Hub & CI Sync Hub

**Enterprise Continuous Improvement, Live Capacity Planning, Shopfloor WIP Control, Energy Intelligence & AMCI Savings Analytics Platform**

[![.NET 8 Web](https://img.shields.io/badge/.NET%208.0-ASP.NET%20Core%20Razor-512BD4?style=for-the-badge&logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![.NET 9 WinForms](https://img.shields.io/badge/.NET%209.0-CISyncHub%20WinForms-059669?style=for-the-badge&logo=windows&logoColor=white)](https://dotnet.microsoft.com/)
[![SQL Server](https://img.shields.io/badge/SQL%20Server-CI__LSS-CC2927?style=for-the-badge&logo=microsoftsqlserver&logoColor=white)](https://www.microsoft.com/sql-server)
[![Chart.js](https://img.shields.io/badge/Chart.js-Interactive%20Analytics-FF6384?style=for-the-badge&logo=chartdotjs&logoColor=white)](https://www.chartjs.org/)
[![ML.NET](https://img.shields.io/badge/ML.NET-Anomaly%20Detection-2563EB?style=for-the-badge&logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/apps/machinelearning-ai/ml-dotnet)

[Overview](#-overview) • [Architecture](#-system-architecture) • [Web Platform Modules](#-web-platform-modules) • [CI Sync Hub](#-ci-sync-hub-8-module-control-center) • [Database Schema](#-database-schema) • [Quick Start](#-quick-start)

</div>

---

## 🎯 Overview

**CI Lean Six Sigma Hub (`CILss`)** is an integrated manufacturing intelligence and Continuous Improvement (CI) platform engineered for **Excelitas Batam**. It unifies six operational pillars into a single high-performance web hub backed by **CI Sync Hub**, an automated 8-module desktop & headless synchronization engine connecting production MES databases, HR attendance systems, SAP demand extracts, and monthly AMCI savings workbooks into **`CI_LSS`**.

---

## 🏗 System Architecture

```mermaid
flowchart LR
    subgraph Sources["Enterprise Data Sources"]
        MLS["Digitmont MLS\n(digimon_lighting)"]
        OPT["Digitmont OPTIC\n(digimon_vision)"]
        AIS["Digitmont AIS\n(dbDigitmontDetection)"]
        HR["Timesoft HR\n(BTMTime / EMPLOYEE)"]
        ZV28["SAP ZV28 Excel\n(Weekly Demand)"]
        AMCI["AMCI Savings Excel\n(SharePoint / OneDrive FY26)"]
    end

    subgraph Sync["CI Sync Hub (.NET 9 WinForms + CLI)"]
        HUB["8-Module Control Center\nDaily & Hourly Scheduler"]
    end

    subgraph DB["Central Data Warehouse"]
        CILSS[("SQL Server\nCI_LSS")]
    end

    subgraph Web["CI Lean Six Sigma Web Hub (.NET 8 Razor)"]
        TRN["Training & DMAIC"]
        CAP["Capacity Planning\n& Simulator"]
        WIP["Live Shopfloor\n3D/2D WIP Map"]
        SAV["AMCI Savings\nTracker"]
        ELC["Electricity &\nkWh/pcs Analytics"]
    end

    MLS --> HUB
    OPT --> HUB
    AIS --> HUB
    HR --> HUB
    ZV28 --> HUB
    AMCI --> HUB
    HUB --> CILSS
    CILSS --> TRN
    CILSS --> CAP
    CILSS --> WIP
    CILSS --> SAV
    CILSS --> ELC
```

---

## 🚀 Web Platform Modules

| Module | Route | Key Capabilities |
| :--- | :--- | :--- |
| **📊 Executive Dashboard** | `/` | Plant-wide KPIs, Lean Six Sigma belt completion charts, and activity overview |
| **🎓 Training Suite** *(Dropdown)* | `/Participants`, `/Participants/Roadmap`, `/Training`, `/Training/Enrollments` | White/Yellow/Green (+TOC)/Black Belt curriculum, DMAIC phase tracking, R0–R5 reviews, CSV import & Excel export |
| **💰 AMCI Savings Tracker** | `/SavingsTracker` | Department savings trend charts (Monthly & Cumulative, Line & Stacked Bar), Actual vs FCST (`$`), auto-mapped `Product Line → Division`, clickable Department Scorecards, project monthly modal, direct `.xlsx` upload & Excel export |
| **⚙️ Capacity Planning** *(Dropdown)* | `/CapacitySimulator`, `/CapacitySimulator/Device`, `/CapacitySimulator/Live` | Machine & Labor utilization simulator, multi-device weekly Load Chart, compact process bottleneck cards with popup drill-down, and Live Capacity Planning (`CI_SQ01` + `CI_WeeklyDemand` + `CI_Employee`) |
| **🏭 Shopfloor Live WIP** | `/Shopfloor` | Real-time `TRIN` / `TROT` / `HOLD` tracking from `dmPChartDetail`, interactive 3D/2D isometric floorplan (loaded on specific device for fast performance), `WIP > Max` alert history modal, and stale unclosed PO notifications |
| **⚡ Electricity Intelligence** *(Dropdown)* | `/Electricity`, `/Electricity/KwhPerPcs`, `/Electricity/DbMapping`, `/Electricity/Improvements` | Daily/Hourly kWh dashboard with 6M 2026 baseline & custom manual baseline, ML.NET anomaly detection, machine `kWh/pcs` allocation, DB mapping, energy improvement tracker, and custom date-range Excel export |

---

## 🔄 CI Sync Hub (8-Module Control Center)

The redesigned **CI Sync Hub** WinForms application provides an executive Control Center displaying live status, synced row counts, and one-click triggers for all 8 pipelines — plus system tray background execution and headless CLI automation.

| # | Sync Module | Source → Destination | Cadence / Behavior |
| :---: | :--- | :--- | :--- |
| **1** | **Employee Master** | `BTMTime.EMPLOYEE` (`AC` active filter) → `CI_Employee` | Daily / On-demand, trims `nchar/char` & deduplicates |
| **2** | **Master Data** | `MLS / OPTIC / AIS` → `CI_Product`, `CI_ProcessGroup`, `CI_Process`, `CI_DeviceProcess`, `CI_EmployeeGroup` | Runtime schema-adaptive merge across divisions |
| **3** | **Daily Yield** | `dmPChart` → `CI_Yield` | Daily (default Last 7 Days) or custom date range |
| **4** | **IE Cycle & Machines** | `dmIECycleTime` / `dmMachines*` → `CI_IECycleTime_Header`, `CI_MachineWorkCell`, `MasterMachines`, `CI_MachinesProcess` | Auto-updates cycle times & machine-process matrix |
| **5** | **Process Qty (QtyIn)** | `dmPChart` → `ProcessQuantity` | Daily accumulated `QuantityIn` / `QuantityOut` per machine |
| **6** | **Live Shopfloor WIP** | `dmPChartDetail` + `dmHoldTransaction` → `CI_LiveWIP` + `CI_WipAlertHistory` | Hourly live replace mode + `WIP > WipMax` alert evaluation |
| **7** | **Weekly Demand (ZV28)** | SAP `ZV28-*.xlsx` → `CI_WeeklyDemand` | Auto-calculates `DemandPerDay (/6)`, `WipMin (30%)`, `WipMax (2×)` |
| **8** | **AMCI Savings Tracker** | Monthly `Master AMCI Project Savings Tracker*.xlsx` (OneDrive/SharePoint monthly folders or URL) → `CI_SavingsProject`, `CI_SavingsMonthly`, `CI_SavingsProductLineMap` | Recursive scan across `01 - January`..`12 - December`, maps Department via `Reference Table`, tracks monthly Actual & FCST (`$`) |

### Headless CLI Automation (Windows Task Scheduler)

```powershell
# Run full 8-module synchronization
CISyncHub.exe --sync-all

# Run targeted sync jobs
CISyncHub.exe --sync-employee
CISyncHub.exe --sync-yield
CISyncHub.exe --sync-wip
CISyncHub.exe --sync-demand --file="C:\Path\ZV28-CSD-141226.xlsx"
CISyncHub.exe --sync-savings --savings-file="C:\Path\2026 Master AMCI Project Savings Tracker December_Batam.xlsx"
CISyncHub.exe --test-conn
```

---

## 🗄 Database Schema

Core SQL scripts live in [`database/`](database/):

- [`database/schema.sql`](database/schema.sql) — Lean Six Sigma Training, Participants, Programs, Modules, Enrollments & Reviews
- [`database/Create_CI_SavingsTracker.sql`](database/Create_CI_SavingsTracker.sql) — `CI_SavingsProductLineMap`, `CI_SavingsProject`, and `CI_SavingsMonthly` (natural primary keys, no artificial identity columns)
- Production operational tables (`CI_Yield`, `CI_Employee`, `CI_LiveWIP`, `CI_WipAlertHistory`, `CI_WeeklyDemand`, `ProcessQuantity`, `CI_IECycleTime_Header`, `CI_MachinesProcess`) are automatically verified and bootstrapped by **CI Sync Hub**.

---

## 📁 Project Structure

```text
CILss/
├── CISyncHub/                      # .NET 9 WinForms & Headless Sync Control Center
│   ├── Models/                     # Sync configurations & result models
│   ├── Services/                   # 8-module sync services (Zero-dependency OpenXML Excel parsers)
│   ├── MainForm.cs                 # Redesigned Control Center & settings persistence
│   ├── MainForm.Designer.cs        # Modern 8-card dashboard & multi-tab UI
│   └── Program.cs                  # GUI + Headless CLI runner
├── Data/                           # Dapper repositories (Capacity, Shopfloor WIP, Savings, Electricity, Training)
├── Models/                         # Domain DTOs & view models
├── Pages/                          # ASP.NET Core Razor Pages
│   ├── CapacitySimulator/          # Simulator, Device Load Chart & Live Capacity
│   ├── Electricity/                # Consumption, kWh/pcs, DB Mapping & Improvements
│   ├── Participants/               # Participants & Roadmap
│   ├── SavingsTracker/             # AMCI Department Savings Trend Dashboard
│   ├── Shared/                     # Unified top navigation layout
│   ├── Shopfloor/                  # Live 3D/2D WIP Management
│   └── Training/                   # Training Programs & Progress
├── Services/                       # ML.NET Energy Anomaly & Excel Export services
├── database/                       # Idempotent SQL Server schema scripts
└── Program.cs                      # DI, Auth, IIS /ci-hub path base & routing
```

---

## 🛠 Quick Start

### Prerequisites
- **.NET 8.0 SDK** (Web Platform) & **.NET 9.0 Windows Desktop SDK** (CI Sync Hub)
- **Microsoft SQL Server 2019 / 2022** (`CI_LSS` database)

### 1. Initialize Database Schema
```powershell
sqlcmd -S "DESKTOP-ABQLQF1\SQLEXPRESS" -d CI_LSS -E -C -i database\schema.sql
sqlcmd -S "DESKTOP-ABQLQF1\SQLEXPRESS" -d CI_LSS -E -C -i database\Create_CI_SavingsTracker.sql
```

### 2. Run the Web Hub
```powershell
dotnet run --project LssTraining.Web.csproj
```

### 3. Build & Launch CI Sync Hub
```powershell
dotnet build CISyncHub\CISyncHub.csproj
.\CISyncHub\bin\Debug\net9.0-windows\CISyncHub.exe
```

---

<div align="center">
  <sub>Built for Continuous Improvement & Operational Excellence · Excelitas Technologies Batam</sub>
</div>
