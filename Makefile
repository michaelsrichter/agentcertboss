# ---------------------------------------------------------------------------
# Uniform EPS demo CLI (per eps-demo-devx / eps-demo-repo-hygiene). Same verbs
# in every repo: dev / test / lint / deploy. Targets auto-detect whether
# backend/frontend have been scaffolded yet so this works before AND after
# `/new-demo` runs — see AGENTS.md.
# ---------------------------------------------------------------------------
.DEFAULT_GOAL := help
.PHONY: help install dev dev-backend dev-frontend test test-backend test-frontend \
        lint lint-backend lint-frontend guidance-lint format deploy bicep-lint

help: ## Show available commands
	@grep -E '^[a-zA-Z_-]+:.*?## .*$$' $(MAKEFILE_LIST) | \
		awk 'BEGIN {FS = ":.*?## "}; {printf "  \033[36m%-16s\033[0m %s\n", $$1, $$2}'

install: ## Install backend + frontend dependencies (once scaffolded)
	@if [ -f frontend/package.json ]; then cd frontend && npm install; fi
	@if [ -f backend/package.json ]; then cd backend && npm install; fi
	@if [ -f backend/AgentCertBoss.sln ]; then dotnet restore backend/AgentCertBoss.sln; fi
	@if [ -f backend/pyproject.toml ]; then cd backend && pip install -e .; elif [ -f backend/requirements.txt ]; then cd backend && pip install -r requirements.txt; fi
	@echo "install done (no-ops silently skip stacks that don't exist yet)"

dev: ## Run the full stack locally (no-ops for parts not scaffolded yet)
	@cd frontend && npm run build
	@dotnet run --project backend/AgentCertBoss.Api/AgentCertBoss.Api.csproj

dev-backend: ## (internal) run the backend dev server if scaffolded
	@if [ -f backend/package.json ]; then cd backend && npm run dev; elif [ -f backend/AgentCertBoss.Api/AgentCertBoss.Api.csproj ]; then dotnet run --project backend/AgentCertBoss.Api/AgentCertBoss.Api.csproj; elif [ -f backend/AgentCertBoss.sln ]; then dotnet run --project backend/AgentCertBoss.Api/AgentCertBoss.Api.csproj; elif [ -f backend/pyproject.toml ] || [ -f backend/requirements.txt ]; then cd backend && func start; else echo "backend/ not scaffolded yet — run '/new-demo' in Copilot Chat or see AGENTS.md"; fi

dev-frontend: ## (internal) run the frontend dev server if scaffolded
	@cd frontend && npm run build

test: ## Run all tests with coverage (FAKE_AI=1 — mandatory per eps-demo-testing-solid)
	@FAKE_AI=1 $(MAKE) test-backend test-frontend

test-backend: ## (internal) run backend tests if scaffolded
	@if [ -f backend/AgentCertBoss.sln ]; then dotnet test backend/AgentCertBoss.sln /p:CollectCoverage=true /p:Threshold=70 /p:ThresholdType=line; elif [ -f backend/package.json ]; then cd backend && npm test; elif [ -f backend/pyproject.toml ] || [ -f backend/requirements.txt ]; then cd backend && pytest; else echo "no backend tests yet"; fi

test-frontend: ## (internal) run frontend tests if scaffolded
	@if [ -f frontend/package.json ]; then cd frontend && npm run test:coverage; else echo "no frontend tests yet"; fi

lint: guidance-lint lint-backend lint-frontend ## Lint guidance + backend + frontend

guidance-lint: ## Validate skills, custom agents, and prompt routing
	python3 tools/validate-guidance.py

lint-backend: ## (internal) lint backend if scaffolded
	@if [ -f backend/AgentCertBoss.sln ]; then dotnet format backend/AgentCertBoss.sln --verify-no-changes --no-restore; elif [ -f backend/package.json ]; then cd backend && npm run lint; elif [ -f backend/pyproject.toml ] || [ -f backend/requirements.txt ]; then cd backend && ruff check .; else echo "no backend to lint yet"; fi

lint-frontend: ## (internal) lint frontend if scaffolded
	@if [ -f frontend/package.json ]; then cd frontend && npm run lint; else echo "no frontend to lint yet"; fi

format: ## Auto-format backend + frontend
	@if [ -f backend/AgentCertBoss.sln ]; then dotnet format backend/AgentCertBoss.sln; fi
	@if [ -f backend/pyproject.toml ] || [ -f backend/requirements.txt ]; then cd backend && ruff format .; fi
	@echo "Frontend JavaScript has no autoformatter configured."

bicep-lint: ## Validate the Bicep templates compile
	az bicep build --file infra/main.bicep --stdout > /dev/null && echo "infra/main.bicep OK"

deploy: ## Deploy the authenticated web app through Bicep and Azure CLI
	pwsh -NoProfile -File tools/deploy-web.ps1 -EnableDemo
