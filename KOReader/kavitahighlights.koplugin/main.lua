--[[--
Sends highlights and notes in EPUBs to Kavita, with Kavita's address and key from Progress sync.

Runs when a book is closed and when the device goes to sleep. Without Wi-Fi, books wait until there is some.
Only what is new, changed or deleted is sent. Nothing comes back from Kavita.

What was sent is kept with the book's own settings, and not in one file for all books: if KOReader loses the
highlights of a book, it loses this as well, so they are not taken for deleted.
--]]

local DataStorage = require("datastorage")
local DocSettings = require("docsettings")
local InfoMessage = require("ui/widget/infomessage")
local LuaSettings = require("luasettings")
local NetworkMgr = require("ui/network/manager")
local ReadHistory = require("readhistory")
local UIManager = require("ui/uimanager")
local WidgetContainer = require("ui/widget/container/widgetcontainer")
local http = require("socket.http")
local logger = require("logger")
local ltn12 = require("ltn12")
local rapidjson = require("rapidjson")
local socket = require("socket")
local socketutil = require("socketutil")

local SENT = "kavita_highlights" -- in the book's settings: creation time -> what Kavita has
local BATCH = 50
local BLOCK_TIMEOUT, TOTAL_TIMEOUT = 10, 20 -- seconds
local NOT_IN_KAVITA = 400

local KavitaHighlights = WidgetContainer:extend{
    name = "kavitahighlights",
    store = nil, -- shared: books that wait for Wi-Fi
}

function KavitaHighlights:init()
    if not KavitaHighlights.store then
        KavitaHighlights.store = LuaSettings:open(DataStorage:getSettingsDir() .. "/kavitahighlights.lua")
    end
    self.pending = KavitaHighlights.store:readSetting("pending", {})
    self.send_pending_task = function() self:sendPending() end
    self.ui.menu:registerToMainMenu(self)
end

function KavitaHighlights:addToMainMenu(menu_items)
    menu_items.kavita_highlights = {
        text = "Send highlights to Kavita",
        help_text = "Sends what is new in all books of the history. This also happens by itself when you close a book.",
        sorting_hint = "tools",
        callback = function()
            NetworkMgr:runWhenOnline(function() self:sendAll() end)
        end,
    }
end

-- Kavita's side

local function getServer()
    local settings = LuaSettings:open(DataStorage:getSettingsDir() .. "/kosync.lua"):readSetting("settings")
    local server = settings and settings.custom_server
    return server and (server:gsub("/+$", ""))
end

-- Returns the status, or nil without a connection
local function request(data)
    local server = getServer()
    local body, err = rapidjson.encode(data)
    if not server or not body then
        logger.warn("KavitaHighlights: nothing sent,", err or "no server in Progress sync")
        return nil
    end

    socketutil:set_timeout(BLOCK_TIMEOUT, TOTAL_TIMEOUT)
    local code = socket.skip(1, http.request{
        url = server .. "/syncs/highlights",
        method = "PUT",
        headers = {
            ["Content-Type"] = "application/json",
            ["Content-Length"] = #body,
        },
        source = ltn12.source.string(body),
        sink = ltn12.sink.table({}),
    })
    socketutil:reset_timeout()
    if code ~= 200 then
        logger.warn("KavitaHighlights: Kavita answered", code)
    end
    return type(code) == "number" and code or nil
end

-- KOReader's side

local function toTimestamp(datetime)
    local year, month, day, hour, min, sec = datetime:match("(%d+)-(%d+)-(%d+) (%d+):(%d+):(%d+)")
    return year and os.time{ year = year, month = month, day = day, hour = hour, min = min, sec = sec }
end

local function getVersion(item)
    return item.datetime_updated or item.datetime
end

-- Returns new and changed highlights, and the ids of deleted ones
local function getChanges(annotations, sent)
    local changed, deleted, existing = {}, {}, {}
    for _, item in ipairs(annotations) do
        -- Bookmarks have no drawer, and positions in a PDF are no text
        if item.drawer and item.datetime and type(item.pos0) == "string" and item.text and item.text ~= "" then
            existing[item.datetime] = true
            local known = sent[item.datetime]
            if not known or known.version ~= getVersion(item) then
                table.insert(changed, item)
            end
        end
    end
    for id in pairs(sent) do
        if not existing[id] then
            table.insert(deleted, id)
        end
    end
    return changed, deleted
end

-- Returns the settings and highlights of a book, the ones in memory if it is open
function KavitaHighlights:getBook(file)
    if self.ui.document and self.ui.document.file == file then
        return self.ui.doc_settings, self.ui.rolling and self.ui.annotation.annotations
    end
    local doc_settings = DocSettings:open(file)
    -- KOReader puts them aside when it opens the EPUB in its PDF engine
    return doc_settings, doc_settings:readSetting("annotations_rolling") or doc_settings:readSetting("annotations")
end

-- Returns how many changes were sent, or nil and Kavita's answer
function KavitaHighlights:sendBook(file)
    local doc_settings, annotations = self:getBook(file)
    if not annotations then return 0 end

    local sent = doc_settings:readSetting(SENT) or {}
    local changed, deleted = getChanges(annotations, sent)
    if #changed + #deleted == 0 then return 0 end

    local hash = doc_settings:readSetting("partial_md5_checksum")
    if not hash then return nil, NOT_IN_KAVITA end

    for first = 1, math.max(#changed, 1), BATCH do
        local highlights = {}
        for i = first, math.min(first + BATCH - 1, #changed) do
            local item = changed[i]
            local known = sent[item.datetime]
            table.insert(highlights, {
                id = item.datetime,
                start = item.pos0,
                text = item.text,
                note = item.note,
                noteChanged = not known or known.note ~= item.note,
                color = item.color,
                chapter = item.chapter,
                created = toTimestamp(item.datetime),
            })
        end

        -- An empty table would become {} instead of []
        local code = request{
            document = hash,
            highlights = #highlights > 0 and highlights or nil,
            deleted = first == 1 and #deleted > 0 and deleted or nil,
        }
        if code ~= 200 then return nil, code end

        for i = first, math.min(first + BATCH - 1, #changed) do
            sent[changed[i].datetime] = { version = getVersion(changed[i]), note = changed[i].note }
        end
        for _, id in ipairs(deleted) do
            sent[id] = nil
        end
        doc_settings:saveSetting(SENT, sent)
        doc_settings:flush() -- KOReader has saved the settings already when it closes a book
    end
    return #changed + #deleted
end

function KavitaHighlights:sendPending()
    if next(self.pending) == nil or not NetworkMgr:isOnline() then return end

    for file in pairs(self.pending) do
        local count, code = self:sendBook(file)
        if count or code == NOT_IN_KAVITA then
            self.pending[file] = nil
        elseif not code then
            break
        end
    end
    KavitaHighlights.store:flush()
end

function KavitaHighlights:sendAll()
    if not getServer() then
        UIManager:show(InfoMessage:new{
            text = "Kavita's address is missing. Set it in Progress sync, as custom sync server.",
        })
        return
    end

    UIManager:show(InfoMessage:new{ text = "Sending highlights to Kavita…", timeout = 1 })
    UIManager:nextTick(function()
        local files = {}
        if self.ui.document then
            files[self.ui.document.file] = true
        end
        for _, item in ipairs(ReadHistory.hist) do
            if DocSettings:hasSidecarFile(item.file) then
                files[item.file] = true
            end
        end

        local changes, unknown, failed = 0, {}, {}
        for file in pairs(files) do
            local count, code = self:sendBook(file)
            if count then
                changes = changes + count
            else
                table.insert(code == NOT_IN_KAVITA and unknown or failed, "• " .. file:gsub(".*/", ""))
            end
            self.pending[file] = not count and code ~= NOT_IN_KAVITA or nil
        end
        KavitaHighlights.store:flush()

        local text = changes > 0 and "Highlights sent to Kavita: " .. changes or "No new highlights for Kavita."
        if #unknown > 0 then
            text = text .. "\n\nNot in Kavita:\n" .. table.concat(unknown, "\n")
        end
        if #failed > 0 then
            text = "Not sent, will try again later:\n" .. table.concat(failed, "\n")
                .. (changes + #unknown > 0 and "\n\n" .. text or "")
        end
        UIManager:show(InfoMessage:new{ text = text })
    end)
end

-- When to send

function KavitaHighlights:onCloseDocument()
    if not self.ui.rolling then return end

    local changed, deleted = getChanges(self.ui.annotation.annotations, self.ui.doc_settings:readSetting(SENT) or {})
    if #changed + #deleted > 0 then
        self.pending[self.ui.document.file] = true
        KavitaHighlights.store:flush()
    end
    self:sendPending()
end

KavitaHighlights.onSuspend = KavitaHighlights.onCloseDocument

function KavitaHighlights:onNetworkConnected()
    UIManager:unschedule(self.send_pending_task)
    UIManager:scheduleIn(2, self.send_pending_task) -- after Progress sync
end

function KavitaHighlights:onCloseWidget()
    UIManager:unschedule(self.send_pending_task)
end

return KavitaHighlights
