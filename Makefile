all: setup build

include ./mkfiles/*.mk

.PHONY: setup
setup:
	@aqua i && mise i

.PHONY: build
build: cs-build

.PHONY: fmt
fmt: cs-fmt

.PHONY: lint
lint: cs-lint

.PHONY: check-clean
check-clean:
	@git status --short
	@test -z "$$(git status --porcelain)"

.PHONY: test
test:
	node --test tests/browser-rum.test.cjs
	bash scripts/with-test-postgres.sh $(MAKE) cs-test

.PHONY: schema-docs
schema-docs:
	bash scripts/with-test-postgres.sh bash scripts/schema-docs.sh

.PHONY: schema-erd
schema-erd:
	liam erd build --format tbls --input docs/schema/schema.json --output-dir pages/schema-erd
