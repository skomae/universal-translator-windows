// Thin DLL wrapper around the bergamot-translator (Marian) native translation
// service. Exports a single plain-C symbol so a .NET harness can P/Invoke it.
//
//   extern "C" __declspec(dllexport) const char* translate(
//       const char* configYamlPath,   // path to config.zhen.yml / config.enzh.yml
//       const char* utf8Text);        // UTF-8 source text
//
// On x64 MSVC the exported (undecorated) name is exactly `translate`.
#include <map>
#include <memory>
#include <mutex>
#include <string>

#include "translator/parser.h"
#include "translator/response.h"
#include "translator/response_options.h"
#include "translator/service.h"

// Narrow usings: `using namespace marian::bergamot` would drag in bergamot's
// `Logger` class, which collides with marian's `Logger` typedef inside
// marian-dev/src/common/logging.h and makes `Logger` ambiguous there.
using marian::bergamot::AsyncService;
using marian::bergamot::parseOptionsFromFilePath;
using marian::bergamot::Response;
using marian::bergamot::ResponseOptions;
using marian::bergamot::TranslationModel;

namespace {
std::mutex g_mutex;
std::unique_ptr<AsyncService> g_service;
// One TranslationModel per config YAML path, loaded lazily and cached so the
// large model files are read from disk only once per language direction.
std::map<std::string, std::shared_ptr<TranslationModel>> g_models;
thread_local std::string g_result;
}  // namespace

extern "C" __declspec(dllexport) const char* translate(const char* configYamlPath,
                                                       const char* utf8Text) {
  std::lock_guard<std::mutex> lock(g_mutex);

  if (!g_service) {
    AsyncService::Config config;
    config.numWorkers = 1;
    config.cacheSize = 0;
    g_service.reset(new AsyncService(config));
  }

  std::string path(configYamlPath ? configYamlPath : "");
  auto found = g_models.find(path);
  if (found == g_models.end()) {
    auto options = parseOptionsFromFilePath(path);
    found = g_models.emplace(path, g_service->createCompatibleModel(options)).first;
  }

  std::promise<Response> promise;
  std::future<Response> future = promise.get_future();
  auto callback = [&promise](Response&& response) { promise.set_value(std::move(response)); };

  g_service->translate(found->second, std::string(utf8Text ? utf8Text : ""),
                       callback, ResponseOptions());
  Response response = future.get();

  g_result = response.target.text;
  return g_result.c_str();
}

// Explicit teardown for clean process exit. The AsyncService and the cached
// TranslationModels are otherwise destroyed as DLL statics during process
// shutdown, where marian's destructors can fault (0xC0000005). Call this once
// when the host is done translating.
extern "C" __declspec(dllexport) void translate_shutdown() {
  std::lock_guard<std::mutex> lock(g_mutex);
  g_models.clear();
  g_service.reset();
}
