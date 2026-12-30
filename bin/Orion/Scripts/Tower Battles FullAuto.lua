-- Tower Battles Full-Auto (Autoexec + Lobby + Map Vote + Skip + Auto Place/Upgrade + Loop)
-- Tamamen açık kaynak, key'siz ve sıfır HTTP isteği içerir.

if getgenv().__TB_FULLAUTO_RUNNING then return end
getgenv().__TB_FULLAUTO_RUNNING = true

repeat task.wait(0.25) until game:IsLoaded()

local Players = game:GetService("Players")
local TeleportService = game:GetService("TeleportService")
local Lighting = game:GetService("Lighting")

local player = Players.LocalPlayer
while not player do
	task.wait(0.2)
	player = Players.LocalPlayer
end

-- Yazılımsal Anti-AFK yedeği (RP2040 HW Anti-AFK ile birlikte)
pcall(function()
	local vu = game:GetService("VirtualUser")
	player.Idled:Connect(function()
		pcall(function()
			vu:CaptureController()
			vu:ClickButton2(Vector2.new())
		end)
	end)
end)

local LOBBY_ID = 45146873
local SURVIVAL_ID = 49707852
local LENGTH_THRESHOLD = 150
local VETO_DELAY = 0.5

local function getMapLength(mapName)
	local mapsInfo = workspace:FindFirstChild("MapsInformation")
	if not mapsInfo then return math.huge end
	local mapData = mapsInfo:FindFirstChild(mapName)
	if not mapData then return math.huge end
	local lengthVal = mapData:FindFirstChild("Length")
	return lengthVal and lengthVal.Value or math.huge
end

local function findShortestMap()
	local bestSlot, bestLength = nil, math.huge
	for _, slot in ipairs({"Map1", "Map2", "Map3"}) do
		local mapObj = workspace:FindFirstChild(slot)
		if mapObj then
			local typeVal = mapObj:FindFirstChild("Type")
			local mapName = typeVal and typeVal.Value
			if mapName and mapName ~= "" then
				local len = getMapLength(mapName)
				if len < bestLength then
					bestLength = len
					bestSlot = slot
				end
			end
		end
	end
	return bestSlot, bestLength
end

-- ==================== LOBİ ====================
if game.PlaceId == LOBBY_ID then
	print("[TB FullAuto] Lobi algılandı, ödüller toplanıyor...")
	task.wait(2)
	pcall(function()
		local sa = workspace:WaitForChild("SurvivalAnalysis", 10)
		if sa then sa:InvokeServer() end
	end)
	task.wait(1)
	while game.PlaceId == LOBBY_ID do
		pcall(function()
			TeleportService:Teleport(SURVIVAL_ID)
		end)
		task.wait(8)
	end
	return
end

-- ==================== BİLİNMEYEN PLACE ====================
if game.PlaceId ~= SURVIVAL_ID then
	pcall(function()
		TeleportService:Teleport(SURVIVAL_ID)
	end)
	return
end

-- ==================== SURVIVAL ====================
print("[TB FullAuto] Survival algılandı.")

-- 1) Harita oylaması & bekleme atlama
task.spawn(function()
	local Vote = workspace:WaitForChild("Vote", 15)
	if Vote then
		for _ = 1, 50 do
			if workspace:FindFirstChild("Map") and workspace:FindFirstChild("Towers") then
				break
			end
			local bestSlot, bestLen = findShortestMap()
			if bestSlot and bestLen <= LENGTH_THRESHOLD then
				pcall(function() Vote:InvokeServer(bestSlot) end)
				break
			else
				pcall(function() Vote:InvokeServer("Veto") end)
				task.wait(VETO_DELAY)
			end
		end
	end
	pcall(function()
		local skip = workspace:WaitForChild("SkipWaitVote", 10)
		if skip then skip:InvokeServer() end
	end)
end)

local Map = workspace:WaitForChild("Map", 90)
local TowersFolder = workspace:WaitForChild("Towers", 90)
local PlacedRemote = workspace:WaitForChild("Placed", 30)
local UpgradeRemote = workspace:WaitForChild("UpgradeTower", 30)

if not Map or not TowersFolder or not PlacedRemote then
	warn("[TB FullAuto] Harita veya remote yüklenemedi, lobiye dönülüyor.")
	task.wait(2)
	pcall(function() TeleportService:Teleport(LOBBY_ID) end)
	return
end

-- 2) Oyuncunun kuşanmış olduğu kuleleri oku
local function getEquippedTowers()
	local list = {}
	local pgui = player:WaitForChild("PlayerGui", 20)
	local stats = pgui and pgui:FindFirstChild("Stats")
	local towersGui = stats and stats:FindFirstChild("Towers")
	local towerInfo = workspace:FindFirstChild("TowerInformation")

	if towersGui then
		for _, slot in ipairs(towersGui:GetChildren()) do
			local tName = nil
			if slot:FindFirstChild("Tower") and slot.Tower:IsA("StringValue") then
				tName = slot.Tower.Value
			elseif slot:IsA("GuiButton") or slot:IsA("Frame") then
				local lbl = slot:FindFirstChild("TowerName") or slot:FindFirstChild("Name")
				if lbl and lbl:IsA("StringValue") then
					tName = lbl.Value
				elseif slot.Name ~= "UIListLayout" and slot.Name ~= "UIGridLayout" then
					tName = slot.Name
				end
			end
			if tName and tName ~= "" and tName ~= "Nothing" then
				local cost = 999999
				local tType = "Low"
				if towerInfo and towerInfo:FindFirstChild(tName) then
					local info = towerInfo[tName]
					if info:FindFirstChild("Cost") then cost = info.Cost.Value end
					if info:FindFirstChild("Type") then tType = info.Type.Value end
				else
					local placeModel = Lighting:FindFirstChild("Placement") and Lighting.Placement:FindFirstChild(tName)
					if placeModel and placeModel:FindFirstChild("Type") then
						tType = placeModel.Type.Value
					end
				end
				table.insert(list, { name = tName, cost = cost, towerType = tType })
			end
		end
	end

	-- Ucuzdan pahalıya sırala (Farm'ı sona bırak, önce savunma kulesi)
	table.sort(list, function(a, b)
		if a.name == "Farm" and b.name ~= "Farm" then return false end
		if b.name == "Farm" and a.name ~= "Farm" then return true end
		return a.cost < b.cost
	end)
	return list
end

-- 3) Geçerli kule koyma yüzeylerini bul (yola yakınlığa göre sıralı)
local function getPlacementSurfaces()
	local pathPoints = {}
	for _, obj in ipairs(Map:GetDescendants()) do
		if obj:IsA("BasePart") and (obj.Name:lower():find("path") or obj.Name:lower():find("road") or (obj.Parent and obj.Parent.Name:lower():find("waypoint"))) then
			table.insert(pathPoints, obj.Position)
		end
	end

	local surfaces = {}
	for _, obj in ipairs(Map:GetDescendants()) do
		if obj:IsA("BasePart") then
			local teamVal = obj:FindFirstChild("Team")
			if teamVal and teamVal.Value == player.TeamColor then
				local minDist = math.huge
				for _, pp in ipairs(pathPoints) do
					local d = (obj.Position - pp).Magnitude
					if d < minDist then minDist = d end
				end
				table.insert(surfaces, { part = obj, typeName = obj.Name, dist = minDist })
			end
		end
	end

	table.sort(surfaces, function(a, b) return a.dist < b.dist end)
	return surfaces
end

local function isGameEnded()
	local pgui = player:FindFirstChild("PlayerGui")
	if not pgui then return false end
	for _, obj in ipairs(pgui:GetDescendants()) do
		if obj:IsA("GuiObject") and obj.Visible then
			local n = obj.Name:lower()
			if n == "gameover" or n == "victory" or n == "defeat" or n == "returntolobby" then
				return true
			end
		end
	end
	return false
end

local function tryPlaceTower(towerEntry, surfaces)
	for _, surf in ipairs(surfaces) do
		local part = surf.part
		if part and part.Parent and (surf.typeName == towerEntry.towerType or (towerEntry.towerType == "Low" and surf.typeName == "Grass")) then
			local topY = part.Position.Y + (part.Size.Y * 0.5)
			local halfX = math.max(1, math.floor(part.Size.X * 0.35))
			local halfZ = math.max(1, math.floor(part.Size.Z * 0.35))
			local step = 4
			for dx = -halfX, halfX, step do
				for dz = -halfZ, halfZ, step do
					local pos = Vector3.new(part.Position.X + dx, topY, part.Position.Z + dz)
					local ok, res = pcall(function()
						return PlacedRemote:InvokeServer(pos, 0, towerEntry.name, part)
					end)
					if ok and res == true then
						return true
					end
				end
			end
		end
	end
	return false
end

local function tryUpgradeOwnTowers()
	if not UpgradeRemote then return end
	for _, t in ipairs(TowersFolder:GetChildren()) do
		local towerData = t:FindFirstChild("Tower")
		local owner = towerData and towerData:FindFirstChild("Owner")
		local up1 = towerData and towerData:FindFirstChild("UP1")
		if owner and owner.Value == player and up1 and up1.Value <= 3 then
			pcall(function()
				UpgradeRemote:InvokeServer(t.Name)
			end)
			task.wait(0.15)
		end
	end
end

print("[TB FullAuto] Maç otomasyonu başlatıldı.")
local equipped = getEquippedTowers()
local surfaces = getPlacementSurfaces()
local startTime = os.clock()

while game.PlaceId == SURVIVAL_ID do
	if #equipped == 0 then
		equipped = getEquippedTowers()
	end
	if #surfaces == 0 then
		surfaces = getPlacementSurfaces()
	end

	-- Mevcut kuleleri yükselt
	tryUpgradeOwnTowers()

	-- Kule koymayı dene
	for _, towerEntry in ipairs(equipped) do
		if tryPlaceTower(towerEntry, surfaces) then
			task.wait(0.25)
			break
		end
	end

	-- Maç bittiyse lobiye dön (oradan tekrar Survival'a döner)
	if isGameEnded() or (os.clock() - startTime > 1200) then
		print("[TB FullAuto] Maç bitti, lobiye dönülüyor...")
		task.wait(3)
		pcall(function()
			TeleportService:Teleport(LOBBY_ID)
		end)
		task.wait(8)
	end

	task.wait(1.5)
end
