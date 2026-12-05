PLUGIN ?= Loadmon
SDK_TOOL ?= $(HOME)/.local/bin/logiplugintool
DOTNET_ROOT ?= $(shell brew --prefix dotnet)/libexec
DOTNET_ROLL_FORWARD ?= Major
PLUGIN_LINKS ?= $(HOME)/Library/Application Support/Logi/LogiPluginService/Plugins
export DOTNET_ROOT DOTNET_ROLL_FORWARD

project = $(wildcard $(PLUGIN)/*.csproj)
build_dir = $(CURDIR)/$(PLUGIN)/bin/Release
metadata = $(PLUGIN)/metadata/LoupedeckPackage.yaml
plugin_name = $(shell awk '/^name: / { print $$2; exit }' "$(metadata)")
package_path = $(CURDIR)/$(PLUGIN)/bin/$(plugin_name).lplug4

.PHONY: build package install-local

build:
	dotnet build "$(project)" -c Release

package: build
	"$(SDK_TOOL)" pack "$(build_dir)" "$(package_path)"
	"$(SDK_TOOL)" verify "$(package_path)"

install-local: build
	mkdir -p "$(PLUGIN_LINKS)"
	printf '%s/\n' "$(build_dir)" > "$(PLUGIN_LINKS)/$(plugin_name).link"
	open "loupedeck:plugin/$(plugin_name)/reload"
