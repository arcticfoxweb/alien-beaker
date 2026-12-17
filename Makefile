ALIEN_DIR := vendor/alien
ALIEN_BIN := $(ALIEN_DIR)/build/alien
ALIEN_RUN := $(ALIEN_DIR)/build/alien-run
ALIEN_LIB := $(ALIEN_DIR)/lib

.PHONY: bootstrap verify clean

bootstrap:
	@set -euo pipefail; \
	pin=$$(tr -d '[:space:]' < ALIEN_PIN.txt); \
	if [ ! -d "$(ALIEN_DIR)/.git" ]; then \
		mkdir -p vendor; \
		git clone --depth 1 https://github.com/alienlang/alien.git "$(ALIEN_DIR)"; \
	fi; \
	cd "$(ALIEN_DIR)"; \
	cur=$$(git rev-parse HEAD); \
	if [ "$$cur" != "$$pin" ]; then \
		git fetch --depth 1 origin "$$pin" && git checkout "$$pin"; \
	fi; \
	mkdir -p build; \
	if [ ! -x build/alien-compiler ]; then \
		s0d=$$(mktemp -d build/.stage0.XXXXXX); \
		trap 'rm -rf -- "$$s0d"' EXIT; \
		nice -n 10 gcc -O2 -std=c11 -Wall -Wextra -o "$$s0d/stage0_vm" tools/bootstrap/stage0_vm.c -lm; \
		nice -n 10 "$$s0d/stage0_vm" --bootstrap src/xa_compiler_all.aln build/alien-compiler; \
	fi; \
	nice -n 10 make NO_CACHE=1 COMPILER=build/alien-compiler build/alien build/alien-run

verify:
	./scripts/verify_toolchain.sh

clean:
	rm -rf build
