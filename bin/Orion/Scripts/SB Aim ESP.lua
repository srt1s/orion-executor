-- South Bronx (Universal) Temiz Aimbot & ESP
-- Tamamen açık kaynak, key'siz, sıfır HTTP isteği ve sıfır hook (çökme riski yok).
-- Menü aç/kapa: RightShift | Aimbot: Sağ Tık (basılı tut)

if getgenv().__SB_AIM_ESP_LOADED then
	warn("[SB Aim ESP] Zaten açık (RightShift ile menüyü aç/kapa).")
	return
end
getgenv().__SB_AIM_ESP_LOADED = true

local Players = game:GetService("Players")
local RunService = game:GetService("RunService")
local UserInputService = game:GetService("UserInputService")
local CoreGui = game:GetService("CoreGui")

local LocalPlayer = Players.LocalPlayer
local Camera = workspace.CurrentCamera

local Settings = {
	EspEnabled = true,
	AimEnabled = true,
	WallCheck = true,
	TargetPart = "Head", -- "Head" veya "HumanoidRootPart"
	FovRadius = 140,
	Smoothness = 0.28,   -- 0.10 (yumuşak) -> 1.0 (anında)
	MaxDistance = 800,
}

-- ==================== FOV ÇEMBERİ (OPSİYONEL DRAWING) ====================
local fovCircle = nil
pcall(function()
	if Drawing and Drawing.new then
		fovCircle = Drawing.new("Circle")
		fovCircle.Thickness = 1.5
		fovCircle.NumSides = 48
		fovCircle.Radius = Settings.FovRadius
		fovCircle.Filled = false
		fovCircle.Color = Color3.fromRGB(110, 170, 255)
		fovCircle.Transparency = 0.75
		fovCircle.Visible = Settings.AimEnabled
	end
end)

-- ==================== ESP (HIGHLIGHT + İSİM/HP/MESAFE) ====================
local espObjects = {}

local function removeEsp(player)
	local pack = espObjects[player]
	if pack then
		for _, obj in ipairs(pack) do
			if obj and obj.Parent then
				pcall(function() obj:Destroy() end)
			end
		end
		espObjects[player] = nil
	end
end

local function applyEspToCharacter(player, char)
	removeEsp(player)
	if not Settings.EspEnabled or player == LocalPlayer or not char then return end

	local head = char:WaitForChild("Head", 5)
	local hum = char:FindFirstChildOfClass("Humanoid")
	if not head then return end

	local hl = Instance.new("Highlight")
	hl.Name = "SB_ESP_HL"
	hl.Adornee = char
	hl.DepthMode = Enum.HighlightDepthMode.AlwaysOnTop
	hl.FillColor = Color3.fromRGB(255, 75, 75)
	hl.FillTransparency = 0.65
	hl.OutlineColor = Color3.fromRGB(255, 255, 255)
	hl.OutlineTransparency = 0.1
	hl.Parent = CoreGui

	local bb = Instance.new("BillboardGui")
	bb.Name = "SB_ESP_TAG"
	bb.Adornee = head
	bb.Size = UDim2.fromOffset(140, 36)
	bb.StudsOffset = Vector3.new(0, 2.3, 0)
	bb.AlwaysOnTop = true
	bb.Parent = CoreGui

	local lbl = Instance.new("TextLabel")
	lbl.Size = UDim2.fromScale(1, 1)
	lbl.BackgroundTransparency = 1
	lbl.Font = Enum.Font.GothamSemibold
	lbl.TextSize = 12
	lbl.TextColor3 = Color3.fromRGB(245, 245, 245)
	lbl.TextStrokeTransparency = 0.35
	lbl.Text = player.Name
	lbl.Parent = bb

	espObjects[player] = { hl, bb, lbl, char, hum }
end

local function hookPlayer(player)
	if player == LocalPlayer then return end
	player.CharacterAdded:Connect(function(char)
		task.wait(0.25)
		applyEspToCharacter(player, char)
	end)
	if player.Character then
		task.spawn(applyEspToCharacter, player, player.Character)
	end
end

for _, p in ipairs(Players:GetPlayers()) do
	hookPlayer(p)
end
Players.PlayerAdded:Connect(hookPlayer)
Players.PlayerRemoving:Connect(removeEsp)

local function refreshAllEsp()
	for _, p in ipairs(Players:GetPlayers()) do
		if p ~= LocalPlayer then
			if Settings.EspEnabled and p.Character then
				applyEspToCharacter(p, p.Character)
			else
				removeEsp(p)
			end
		end
	end
end

-- ==================== AIMBOT ====================
local function isVisible(part, char)
	if not Settings.WallCheck then return true end
	local origin = Camera.CFrame.Position
	local dir = part.Position - origin
	local params = RaycastParams.new()
	params.FilterType = Enum.RaycastFilterType.Exclude
	local ignore = { Camera }
	if LocalPlayer.Character then
		table.insert(ignore, LocalPlayer.Character)
	end
	params.FilterDescendantsInstances = ignore
	local result = workspace:Raycast(origin, dir, params)
	if not result then return true end
	return result.Instance:IsDescendantOf(char)
end

local function getClosestTarget()
	local mousePos = UserInputService:GetMouseLocation()
	local bestPart = nil
	local bestDist = Settings.FovRadius

	for _, p in ipairs(Players:GetPlayers()) do
		if p ~= LocalPlayer and p.Character then
			local hum = p.Character:FindFirstChildOfClass("Humanoid")
			local part = p.Character:FindFirstChild(Settings.TargetPart) or p.Character:FindFirstChild("HumanoidRootPart")
			if hum and hum.Health > 0 and part then
				local worldDist = (part.Position - Camera.CFrame.Position).Magnitude
				if worldDist <= Settings.MaxDistance then
					local screenPos, onScreen = Camera:WorldToViewportPoint(part.Position)
					if onScreen then
						local dist2D = (Vector2.new(screenPos.X, screenPos.Y) - mousePos).Magnitude
						if dist2D < bestDist and isVisible(part, p.Character) then
							bestDist = dist2D
							bestPart = part
						end
					end
				end
			end
		end
	end
	return bestPart
end

-- ==================== KÜÇÜK KOYU MENÜ ====================
local gui = Instance.new("ScreenGui")
gui.Name = "SB_AimEsp_UI"
gui.ResetOnSpawn = false
gui.Parent = CoreGui

local frame = Instance.new("Frame")
frame.Size = UDim2.fromOffset(220, 232)
frame.Position = UDim2.new(0, 24, 0.5, -116)
frame.BackgroundColor3 = Color3.fromRGB(22, 24, 30)
frame.BorderSizePixel = 0
frame.Active = true
frame.Draggable = true
frame.Parent = gui

Instance.new("UICorner", frame).CornerRadius = UDim.new(0, 8)
local stroke = Instance.new("UIStroke", frame)
stroke.Color = Color3.fromRGB(58, 64, 82)
stroke.Thickness = 1

local title = Instance.new("TextLabel")
title.Size = UDim2.new(1, -16, 0, 28)
title.Position = UDim2.fromOffset(10, 4)
title.BackgroundTransparency = 1
title.Font = Enum.Font.GothamBold
title.TextSize = 13
title.TextXAlignment = Enum.TextXAlignment.Left
title.TextColor3 = Color3.fromRGB(235, 240, 255)
title.Text = "SB Aim & ESP  (RightShift)"
title.Parent = frame

local function makeBtn(y, text, cb)
	local b = Instance.new("TextButton")
	b.Size = UDim2.new(1, -20, 0, 28)
	b.Position = UDim2.fromOffset(10, y)
	b.BackgroundColor3 = Color3.fromRGB(34, 38, 48)
	b.BorderSizePixel = 0
	b.Font = Enum.Font.Gotham
	b.TextSize = 12
	b.TextColor3 = Color3.fromRGB(225, 230, 240)
	b.Text = text
	b.Parent = frame
	Instance.new("UICorner", b).CornerRadius = UDim.new(0, 6)
	b.MouseButton1Click:Connect(function() cb(b) end)
	return b
end

makeBtn(36, "ESP: Açık", function(b)
	Settings.EspEnabled = not Settings.EspEnabled
	b.Text = "ESP: " .. (Settings.EspEnabled and "Açık" or "Kapalı")
	refreshAllEsp()
end)

makeBtn(70, "Aimbot (Sağ Tık): Açık", function(b)
	Settings.AimEnabled = not Settings.AimEnabled
	b.Text = "Aimbot (Sağ Tık): " .. (Settings.AimEnabled and "Açık" or "Kapalı")
end)

makeBtn(104, "Wall Check: Açık", function(b)
	Settings.WallCheck = not Settings.WallCheck
	b.Text = "Wall Check: " .. (Settings.WallCheck and "Açık" or "Kapalı")
end)

makeBtn(138, "Hedef: Head", function(b)
	Settings.TargetPart = (Settings.TargetPart == "Head") and "HumanoidRootPart" or "Head"
	b.Text = "Hedef: " .. (Settings.TargetPart == "Head" and "Head" or "Body")
end)

makeBtn(172, "FOV: 140  (Tıkla +20 / Sıfırla)", function(b)
	Settings.FovRadius = Settings.FovRadius + 20
	if Settings.FovRadius > 260 then Settings.FovRadius = 80 end
	b.Text = "FOV: " .. Settings.FovRadius .. "  (Tıkla +20 / Sıfırla)"
end)

makeBtn(206, "Yumuşaklık: 0.28  (Değiştir)", function(b)
	local steps = { 0.15, 0.28, 0.45, 0.70, 1.0 }
	local idx = 1
	for i, v in ipairs(steps) do
		if math.abs(Settings.Smoothness - v) < 0.02 then idx = (i % #steps) + 1 break end
	end
	Settings.Smoothness = steps[idx]
	b.Text = string.format("Yumuşaklık: %.2f  (Değiştir)", Settings.Smoothness)
end)

UserInputService.InputBegan:Connect(function(input, gp)
	if not gp and input.KeyCode == Enum.KeyCode.RightShift then
		frame.Visible = not frame.Visible
	end
end)

-- ==================== ANA DÖNGÜ ====================
RunService.RenderStepped:Connect(function()
	Camera = workspace.CurrentCamera
	if not Camera then return end

	if fovCircle then
		fovCircle.Position = UserInputService:GetMouseLocation()
		fovCircle.Radius = Settings.FovRadius
		fovCircle.Visible = Settings.AimEnabled and frame.Visible or Settings.AimEnabled
	end

	-- ESP HP & Mesafe güncelle
	if Settings.EspEnabled then
		local myRoot = LocalPlayer.Character and LocalPlayer.Character:FindFirstChild("HumanoidRootPart")
		for p, pack in pairs(espObjects) do
			local lbl, char, hum = pack[3], pack[4], pack[5]
			if lbl and lbl.Parent and char and char.Parent then
				local root = char:FindFirstChild("HumanoidRootPart")
				local hp = hum and math.floor(hum.Health) or 0
				local dist = (myRoot and root) and math.floor((myRoot.Position - root.Position).Magnitude) or 0
				lbl.Text = string.format("%s\n[%d HP | %dm]", p.Name, hp, dist)
			else
				removeEsp(p)
			end
		end
	end

	-- Aimbot (Sağ Tık basılıyken)
	if Settings.AimEnabled and UserInputService:IsMouseButtonPressed(Enum.UserInputType.MouseButton2) then
		local target = getClosestTarget()
		if target then
			local goal = CFrame.new(Camera.CFrame.Position, target.Position)
			Camera.CFrame = Camera.CFrame:Lerp(goal, Settings.Smoothness)
		end
	end
end)

print("[SB Aim ESP] Yüklendi! Sağ tık ile aim, RightShift ile menü.")
