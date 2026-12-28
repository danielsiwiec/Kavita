-- Tests the plugin without KOReader. In this directory: lua5.1 test.lua
-- KOReader itself is replaced by the few functions the plugin uses

local online, answer, requests, shown, scheduled, files, history
local stubs = {
    ["datastorage"] = { getSettingsDir = function() return "settings" end },
    ["logger"] = { warn = function() end },
    ["ltn12"] = { source = { string = function(s) return s end }, sink = { table = function() end } },
    ["rapidjson"] = { encode = function(data) requests[#requests + 1] = data; return "json" end },
    ["socket"] = { skip = function(n, ...) return select(n + 1, ...) end },
    ["socketutil"] = { set_timeout = function() end, reset_timeout = function() end },
    ["ui/widget/infomessage"] = { new = function(_, o) return o end },
    ["ui/widget/container/widgetcontainer"] = {
        extend = function(_, class)
            class.__index = class
            function class:new(o) setmetatable(o, class); o:init(); return o end
            return class
        end,
    },
    ["ui/network/manager"] = {
        isOnline = function() return online end,
        runWhenOnline = function(_, callback) if online then callback() end end,
    },
    ["ui/uimanager"] = {
        show = function(_, widget) shown = widget.text end,
        nextTick = function(_, callback) callback() end,
        scheduleIn = function(_, _, task) scheduled = task end,
        unschedule = function(_, task) if scheduled == task then scheduled = nil end end,
    },
}
stubs["socket.http"] = { request = function(r)
    requests[#requests].url, requests[#requests].method = r.url, r.method
    if not online then return nil, "timeout" end
    local code = type(answer) == "function" and answer(requests[#requests]) or answer
    return 1, code
end }

-- Settings files. Only what was flushed is still there when a file is opened again
local function copy(value)
    if type(value) ~= "table" then return value end
    local result = {}
    for k, v in pairs(value) do result[k] = copy(v) end
    return result
end
local Settings = {}
Settings.__index = Settings
function Settings:open(file) return setmetatable({ file = file, data = copy(files[file] or {}) }, Settings) end
function Settings:hasSidecarFile(file) return files[file] ~= nil end
function Settings:readSetting(key, default)
    if self.data[key] == nil then self.data[key] = default end
    return self.data[key]
end
function Settings:saveSetting(key, value) self.data[key] = value end
function Settings:flush() files[self.file] = copy(self.data) end
stubs["luasettings"], stubs["docsettings"] = Settings, Settings

for name, module in pairs(stubs) do
    package.preload[name] = function() return module end
end
package.preload["readhistory"] = function() return setmetatable({}, { __index = function() return history end }) end

local Plugin

local function highlight(second, fields)
    local item = {
        datetime = "2026-12-28 20:15:" .. second, drawer = "lighten", color = "gray", text = "Text " .. second,
        page = "/body/DocFragment[2]/body/p/text().0", pos0 = "/body/DocFragment[2]/body/p/text().0", chapter = "One",
    }
    for k, v in pairs(fields or {}) do item[k] = v end
    return item
end

-- Opens a book in KOReader's reader
local function open(file, annotations, paging)
    local doc_settings = Settings:open(file)
    doc_settings:saveSetting("partial_md5_checksum", "hash of " .. file)
    doc_settings:saveSetting("annotations", annotations or doc_settings:readSetting("annotations") or {})
    doc_settings:flush()
    return Plugin:new{ ui = {
        menu = { registerToMainMenu = function() end },
        rolling = not paging and {} or nil,
        document = { file = file },
        doc_settings = doc_settings,
        annotation = { annotations = doc_settings:readSetting("annotations") },
    } }
end

local function openFileManager()
    return Plugin:new{ ui = { menu = { registerToMainMenu = function() end } } }
end

local function sendFromMenu(plugin)
    local items = {}
    plugin:addToMainMenu(items)
    items.kavita_highlights.callback()
end

local function equal(expected, actual, what)
    if expected ~= actual then
        error((what or "value") .. ": expected " .. tostring(expected) .. ", got " .. tostring(actual), 2)
    end
end

local tests = {}

function tests.sends_new_highlights_when_the_book_is_closed()
    open("a.epub", { highlight("01", { note = "My note" }), highlight("02") }):onCloseDocument()
    equal(1, #requests, "requests")
    equal("https://kavita/KEY/syncs/highlights", requests[1].url)
    equal("PUT", requests[1].method)
    equal("hash of a.epub", requests[1].document)
    equal(nil, requests[1].deleted)
    equal(2, #requests[1].highlights)
    local first = requests[1].highlights[1]
    equal("2026-12-28 20:15:01", first.id)
    equal("/body/DocFragment[2]/body/p/text().0", first.start)
    equal("Text 01", first.text)
    equal("My note", first.note)
    equal(true, first.noteChanged)
    equal("gray", first.color)
    equal("One", first.chapter)
    equal(os.time{ year = 2026, month = 12, day = 28, hour = 20, min = 15, sec = 1 }, first.created)
end

function tests.sends_nothing_twice()
    open("a.epub", { highlight("01") }):onCloseDocument()
    open("a.epub"):onCloseDocument()
    open("a.epub"):onSuspend()
    equal(1, #requests, "requests")
end

function tests.sends_only_what_changed()
    local plugin = open("a.epub", { highlight("01", { note = "Same" }), highlight("02", { note = "Old" }), highlight("03") })
    plugin:onSuspend()
    local annotations = plugin.ui.annotation.annotations
    annotations[1].color, annotations[1].datetime_updated = "red", "2026-12-28 21:00:00"
    annotations[2].note, annotations[2].datetime_updated = nil, "2026-12-28 21:00:01"
    plugin:onCloseDocument()
    equal(2, #requests, "requests")
    equal(2, #requests[2].highlights)
    equal("red", requests[2].highlights[1].color)
    equal(false, requests[2].highlights[1].noteChanged, "note 1 changed")
    equal(nil, requests[2].highlights[2].note)
    equal(true, requests[2].highlights[2].noteChanged, "note 2 changed")
end

function tests.sends_deleted_highlights()
    local plugin = open("a.epub", { highlight("01"), highlight("02") })
    plugin:onSuspend()
    table.remove(plugin.ui.annotation.annotations, 1)
    plugin:onCloseDocument()
    equal(nil, requests[2].highlights)
    equal(1, #requests[2].deleted)
    equal("2026-12-28 20:15:01", requests[2].deleted[1])
    plugin:onCloseDocument()
    equal(2, #requests, "requests")
end

function tests.deletes_nothing_when_koreader_lost_the_book_settings()
    open("a.epub", { highlight("01") }):onCloseDocument()
    files["a.epub"] = nil
    open("a.epub"):onCloseDocument()
    equal(1, #requests, "requests")
end

function tests.deletes_nothing_when_the_epub_is_opened_in_the_pdf_engine()
    open("a.epub", { highlight("01") }):onCloseDocument()
    files["a.epub"].annotations_rolling, files["a.epub"].annotations = files["a.epub"].annotations, {}
    local plugin = open("a.epub", nil, true)
    plugin:onCloseDocument()
    history = { { file = "a.epub" } }
    sendFromMenu(plugin)
    sendFromMenu(openFileManager())
    equal(1, #requests, "requests")
end

function tests.skips_bookmarks_and_pdf_positions()
    open("a.epub", { highlight("01", { drawer = false }), highlight("02", { pos0 = { x = 1, y = 2 } }), highlight("03", { text = "" }) }):onCloseDocument()
    equal(0, #requests, "requests")
end

function tests.waits_for_wifi()
    online = false
    open("a.epub", { highlight("01") }):onCloseDocument()
    open("b.epub", { highlight("02") }):onCloseDocument()
    equal(0, #requests, "requests")
    -- KOReader was restarted in between
    Plugin.store = nil
    local plugin = openFileManager()
    online = true
    plugin:onNetworkConnected()
    scheduled()
    equal(2, #requests, "requests")
    plugin:onNetworkConnected()
    scheduled()
    equal(2, #requests, "requests")
end

function tests.forgets_the_task_when_the_book_is_closed()
    local plugin = open("a.epub")
    plugin:onNetworkConnected()
    plugin:onCloseWidget()
    equal(nil, scheduled)
end

function tests.tries_again_after_an_error_but_not_for_unknown_books()
    answer = function(request) return request.document == "hash of a.epub" and 502 or 400 end
    open("a.epub", { highlight("01") }):onCloseDocument()
    open("b.epub", { highlight("02") }):onCloseDocument()
    answer, requests = 200, {}
    openFileManager():sendPending()
    equal(1, #requests, "requests")
    equal("hash of a.epub", requests[1].document)
    -- It could have been added to Kavita since
    open("b.epub"):onCloseDocument()
    equal("hash of b.epub", requests[2].document)
end

function tests.sends_many_in_parts()
    local annotations = {}
    for i = 1, 120 do annotations[i] = highlight(tostring(100 + i)) end
    answer = function() return #requests == 3 and 502 or 200 end
    open("a.epub", annotations):onCloseDocument()
    equal(3, #requests, "requests")
    equal(50, #requests[1].highlights)
    equal(20, #requests[3].highlights)
    answer = 200
    open("a.epub"):onCloseDocument()
    equal(4, #requests, "requests")
    equal(20, #requests[4].highlights)
    equal("Text 201", requests[4].highlights[1].text)
end

function tests.menu_sends_all_books_and_says_what_happened()
    open("dir/a.epub", { highlight("01"), highlight("02") })
    open("dir/b.epub", { highlight("03") })
    open("dir/c.epub", { highlight("04") })
    history = { { file = "dir/a.epub" }, { file = "dir/b.epub" }, { file = "dir/c.epub" }, { file = "never opened.epub" } }
    answer = function(request)
        return request.document == "hash of dir/b.epub" and 400 or request.document == "hash of dir/c.epub" and 500 or 200
    end
    sendFromMenu(openFileManager())
    equal("Not sent, will try again later:\n• c.epub\n\nHighlights sent to Kavita: 2\n\nNot in Kavita:\n• b.epub", shown)
    answer, requests = 200, {}
    openFileManager():sendPending()
    equal(1, #requests, "requests")
    equal("hash of dir/c.epub", requests[1].document)
    history = {}
    sendFromMenu(openFileManager())
    equal("No new highlights for Kavita.", shown)
end

function tests.menu_asks_for_the_address()
    files["settings/kosync.lua"] = nil
    sendFromMenu(open("a.epub", { highlight("01") }))
    equal(0, #requests, "requests")
    equal("Kavita's address is missing. Set it in Progress sync, as custom sync server.", shown)
end

local names, failed = {}, 0
for name in pairs(tests) do names[#names + 1] = name end
table.sort(names)
for _, name in ipairs(names) do
    online, answer, requests, shown, scheduled, history = true, 200, {}, nil, nil, {}
    files = { ["settings/kosync.lua"] = { settings = { custom_server = "https://kavita/KEY/" } } }
    Plugin = dofile("kavitahighlights.koplugin/main.lua")
    local ok, err = pcall(tests[name])
    print((ok and "ok      " or "FAILED  ") .. name .. (ok and "" or "\n        " .. tostring(err)))
    if not ok then failed = failed + 1 end
end
print(#names .. " tests, " .. failed .. " failed")
os.exit(failed == 0 and 0 or 1)
