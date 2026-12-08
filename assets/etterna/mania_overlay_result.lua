local output = "Save/ManiaOverlayResult.txt"
local beforePlay = "Save/ManiaOverlayPreviousScore.txt"

local function singleLine(text)
    return tostring(text or ""):gsub("[\r\n]", " ")
end

local function write(path, text)
    local file = RageFileUtil.CreateRageFile()
    if file:Open(path, 2) then
        file:Write(text)
        file:Close()
    end
    file:destroy()
end

local function read(path)
    local file = RageFileUtil.CreateRageFile()
    local text = nil
    if file:Open(path, 1) then
        text = file:Read()
        file:Close()
    end
    file:destroy()
    return text
end

local function hex(bytes)
    return (bytes:gsub(".", function(byte) return string.format("%02X", string.byte(byte)) end))
end

return Def.ActorFrame {
    OnCommand = function()
        write(output, "")
        local screen = SCREENMAN:GetTopScreen():GetName()
        local score = SCOREMAN:GetMostRecentScore()
        if screen == "ScreenGameplay" then
            write(beforePlay, score and score:GetScoreKey() or "-")
            return
        end

        local previous = read(beforePlay)
        write(beforePlay, "")
        local song = GAMESTATE:GetCurrentSong()
        local steps = GAMESTATE:GetCurrentSteps(PLAYER_1)
        if not previous or previous == "" or not song or not steps or not score or
            score:GetScoreKey() == previous or
            score:GetChartKey() ~= steps:GetChartKey() or score:GetWifeGrade() == "Grade_Failed" then
            return
        end

        local ssr = score:GetSkillsetSSR("Overall")
        if not ssr or ssr <= 0 then return end

        local fields = {
            singleLine(song:GetDisplayMainTitle()),
            singleLine(song:GetDisplayArtist()),
            singleLine(steps:GetDifficulty()),
            tostring(score:GetMusicRate()),
            tostring(score:GetWifeScore()),
            tostring(ssr),
        }
        local digest = CRYPTMAN:SHA256File(steps:GetFilename())
        if digest and #digest == 32 then
            local version = tostring(steps:GetDifficulty()) .. " " .. tostring(steps:GetMeter())
            local key = hex(digest) .. "-" .. hex(CRYPTMAN:SHA256String(version))
            fields[7] = key
            local scoreKey = score:GetScoreKey()
            if scoreKey and scoreKey:match("^[%w_-]+$") then
                fields[8] = scoreKey
                write("Save/ManiaOverlayPending-" .. scoreKey .. ".txt", table.concat(fields, "\n") .. "\n")
            end
        end
        write(output, table.concat(fields, "\n") .. "\n")
    end,
    OffCommand = function()
        write(output, "")
    end,
}
