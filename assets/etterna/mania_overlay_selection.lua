-- Optional local selection feed for the overlay. Load this actor on ScreenSelectMusic.
local path = "Save/ManiaOverlaySelection.txt"

local function write(value)
    local file = RageFileUtil.CreateRageFile()
    if file:Open(path, 2) then
        file:Write(value)
        file:Close()
    end
    file:destroy()
end

local function publish()
    local steps = GAMESTATE:GetCurrentSteps(PLAYER_1)
    local options = GAMESTATE:GetSongOptionsObject("ModsLevel_Current")
    local key = steps and steps:GetChartKey()
    if key and options then
        write(key .. "\n" .. tostring(options:MusicRate()) .. "\n")
    else
        write("")
    end
end

return Def.ActorFrame {
    OnCommand = function(self) self:playcommand("Pulse") end,
    PulseCommand = function(self)
        publish()
        self:sleep(3):queuecommand("Pulse")
    end,
    CurrentStepsP1ChangedMessageCommand = publish,
    CurrentSongChangedMessageCommand = publish,
    CurrentRateChangedMessageCommand = publish,
    OffCommand = function(self)
        self:stoptweening()
        write("")
    end,
}
