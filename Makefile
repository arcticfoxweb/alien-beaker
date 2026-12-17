ALIEN_DIR := vendor/alien
ALIEN_BIN := $(ALIEN_DIR)/build/alien
ALIEN_RUN := $(ALIEN_DIR)/build/alien-run
ALIEN_LIB := $(ALIEN_DIR)/lib

.PHONY: bootstrap lib-overlay verify mcp-bin test clean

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

lib-overlay:
	@mkdir -p build/lib
	@if [ ! -f build/lib/result.aln ]; then cp -al $(ALIEN_LIB)/. build/lib/; fi
	@cp -f src/*.aln build/lib/

verify:
	./scripts/verify_toolchain.sh

mcp-bin: verify lib-overlay
	$(ALIEN_BIN) --lib-dir build/lib -O1 --file src/mcp_cli.aln --bin build/alien-beaker-mcp

test: verify lib-overlay
	$(ALIEN_RUN) --strict-types --lib-dir build/lib tests/test_drive_store.aln
	$(ALIEN_RUN) --strict-types --lib-dir build/lib tests/test_host_caps.aln
	$(ALIEN_BIN) --acr --strict-types --lib-dir build/lib -O1 --file tests/test_i2p_sam.aln --bin build/test_i2p_sam
	./build/test_i2p_sam --call xa-cli-main
	$(ALIEN_RUN) --lib-dir build/lib tests/test_mcp_server.aln
	$(ALIEN_BIN) --strict-types --caps none --lib-dir build/lib --file src/local_llm.aln --out-obj build/local_llm_check.o
	$(ALIEN_RUN) --lib-dir build/lib tests/test_local_llm.aln
	python3 scripts/colab_train_alien_lora.py --dry-run
	$(MAKE) mcp-bin
	printf '%s\n' '{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}' '{"jsonrpc":"2.0","id":2,"method":"tools/list","params":{}}' | ./build/alien-beaker-mcp --call xa-cli-main | grep -q "hot_reload_and_seed" && echo "[PASS] build/alien-beaker-mcp stdio smoke OK"

clean:
	rm -rf build
