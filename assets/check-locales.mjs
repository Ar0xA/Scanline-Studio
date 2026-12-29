// Check the shipped translations. Runtime fallback still permits incomplete community packs.
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";

const read = (file) => readFileSync(new URL("locale/" + file, import.meta.url), "utf8");
const manifest = JSON.parse(read("locales.json"));
const english = JSON.parse(read("en.json"));
// Protect technical literals that users need to type or find on disk, including file suffixes.
const literal = /\{[^{}]+\}|%[a-zA-Z%]|his_grid|rig_model_t|rigctl -l|settings\.json(?:\.bak)?(?:\.corrupt)?|history\.db|\.unreadable|scanlinestudio\.app|COPYING(?:\.LESSER)?|LICENSES\.md|L?GPL-3\.0-or-later/g;
const tokens = (s) => s.match(literal)?.sort() ?? [];
const formFields = (s) => s.match(/\{\{\w+\}\}|\b(?:name|value|for|id|type|maxlength)="[^"]*"/g);
const languages = new Set();

for (const { code } of manifest) {
  const language = new Intl.Locale(code).language;
  assert.ok(!languages.has(language), `Duplicate language directory for ${code}`);
  languages.add(language);
  const ui = JSON.parse(read(`${language}.json`));
  assert.deepEqual(Object.keys(ui).sort(), Object.keys(english).sort(), code);
  for (const [key, value] of Object.entries(ui)) {
    assert.equal(typeof value, "string", `${code} ${key}`);
    assert.ok(value.trim() || !english[key].trim(), `${code} ${key} is blank`);
    assert.deepEqual(tokens(value), tokens(english[key]), `${code} ${key}`);
  }

  const menus = ["File", "Configurations", "Calibration", "Tools", "Help"];
  const shortcuts = menus.map((name) => ui["MainWindow.Menu." + name].match(/_(.)/u)?.[1]?.toLowerCase());
  assert.ok(shortcuts.every(Boolean), `Missing menu shortcut in ${code}`);
  assert.equal(new Set(shortcuts).size, menus.length, `Duplicate menu shortcut in ${code}`);

  const dir = language === "en" ? "" : language + "/";
  for (const file of ["help/index.html", "feedback/feedback.html", "feedback/bug.html"]) {
    const translated = read("../" + file.replace("/", "/" + dir));
    assert.ok(translated.includes(`<html lang="${code}">`), `${code} ${file}`);
    if (file.startsWith("feedback/")) {
      assert.deepEqual(formFields(translated), formFields(read("../" + file)), `${code} ${file}`);
    }
  }
}
console.log(`Validated ${languages.size} languages, ${Object.keys(english).length} UI keys and both forms.`);
