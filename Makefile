SHELL := /usr/bin/env bash
ALIEN_DIR := vendor/alien
ALIEN_BIN := $(ALIEN_DIR)/build/alien
ALIEN_RUN := $(ALIEN_DIR)/build/alien-run
ALIEN_LIB := $(ALIEN_DIR)/lib

.PHONY: bootstrap bootstrap-i2pd lib-overlay verify mcp-bin touch-export-bin desktop-daemon desktop-build desktop-test desktop-run test test-live-i2pd clean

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
		git checkout -- . && git fetch --depth 1 origin "$$pin" && git checkout "$$pin"; \
	fi; \
	if [ -f ../../patches/alien-win64-stat.patch ] && git apply --check ../../patches/alien-win64-stat.patch 2>/dev/null; then \
		git apply ../../patches/alien-win64-stat.patch; \
	fi; \
	mkdir -p build; \
	if [ ! -x build/alien-compiler ]; then \
		s0d=$$(mktemp -d build/.stage0.XXXXXX); \
		trap 'rm -rf -- "$$s0d"' EXIT; \
		nice -n 10 gcc -O2 -std=c11 -Wall -Wextra -o "$$s0d/stage0_vm" tools/bootstrap/stage0_vm.c -lm; \
		nice -n 10 "$$s0d/stage0_vm" --bootstrap src/xa_compiler_all.aln build/alien-compiler; \
	fi; \
	nice -n 10 make NO_CACHE=1 assemble build/alien-compiler; \
	nice -n 10 make NO_CACHE=1 COMPILER=build/alien-compiler build/alien build/alien-run

lib-overlay:
	@pin=$$(tr -d '[:space:]' < ALIEN_PIN.txt); \
	if [ ! -f build/lib/.alien_pin ] || [ "$$(cat build/lib/.alien_pin 2>/dev/null)" != "$$pin" ]; then \
		rm -rf build/lib && mkdir -p build/lib && cp -al $(ALIEN_LIB)/. build/lib/ && printf '%s\n' "$$pin" > build/lib/.alien_pin; \
	fi
	@cp -f src/*.aln build/lib/

verify:
	./scripts/verify_toolchain.sh

mcp-bin: verify lib-overlay
	$(ALIEN_BIN) --lib-dir build/lib -O1 --file src/mcp_cli.aln --bin build/alien-beaker-mcp

touch-export-bin: lib-overlay
	$(ALIEN_BIN) --lib-dir build/lib -O1 --file src/touch_export_cli.aln --bin build/alien-touch-export

desktop-daemon: verify lib-overlay touch-export-bin
	$(ALIEN_BIN) --lib-dir build/lib -O1 --file src/desktop_cli.aln --bin build/alien-beaker-desktopd

desktop-build: desktop-daemon
	dotnet build desktop/AlienBeaker.sln

desktop-test: desktop-daemon
	$(ALIEN_RUN) --lib-dir build/lib tests/test_desktop_bridge.aln
	dotnet test desktop/AlienBeaker.sln --verbosity normal

desktop-run: desktop-daemon
	dotnet run --project desktop/AlienBeaker.Desktop/AlienBeaker.Desktop.csproj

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

bootstrap-i2pd:
	@set -euo pipefail; \
	mkdir -p vendor/i2pd/debs; \
	cd vendor/i2pd/debs; \
	apt-get download i2pd libboost-filesystem1.83.0 libboost-program-options1.83.0 libminiupnpc17; \
	for deb in *.deb; do dpkg-deb -x "$$deb" ..; done; \
	rm -rf ../debs

test-live-i2pd:
	./scripts/test_live_i2pd.sh

clean:
	rm -rf build
