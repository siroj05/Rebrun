-- How an AI squad keeps together. prepare_recoil_live.py (road_rules) puts this in place of o.kompak in v3's
-- LuaRules/ai/gerak_regu.lua, inside GerakBaru(panas, artileri): sp, jarak2, frame, laju, kumpul, statistik and o are
-- the locals of that file, artileri is the AI's table of artillery unitDefIDs.
    -- experimental (user 2026-12-22: "yang sekarang melambat karna ngikutin unit paling lambat"): v3 tied the whole
    -- squad to its slowest member all the time, also deep in its own land, and vehicles lost a quarter of their speed.
    -- Now everybody drives at its own speed while no enemy threat is near. Close to the enemy the squad closes up: it
    -- gathers at the front-most member that is not under fire until most of its strength is there, and those ahead
    -- slow down, the more the further ahead they are. A slow minority and artillery (which stays behind anyway) no
    -- longer set the pace. Measured in 2v2: vehicles at 86 % of their top speed (71 % before), and the same share of
    -- the strength is there in a fight (78 %, 80 % before).
    local RAPAT = .7        -- share of the strength that has to be there; the rest catches up on the way
    local function bahayaDekat(x, z, dx, dz, batas)
        for _, a in ipairs({{0, 0}, {320, 0}, {640, 0}, {960, 0}, {512, 512}, {512, -512}}) do
            if panas(x + dx * a[1] - dz * a[2], z + dz * a[1] + dx * a[2]) > batas then return true end
        end
        return false
    end
    function o.kompak(k, anggota, tx, tz, kuat, bolehKumpul)
        local titik, cx, cz, total = {}, 0, 0, 0
        for i, u in ipairs(anggota) do
            local id = sp.GetUnitDefID(u)
            local def = UnitDefs[id]
            local x, _, z = sp.GetUnitPosition(u)
            -- The stock speed, never the current one: a squad that fires on the move walks at 2 m/s for a while, and the
            -- tanks beside it took that for its normal speed.
            titik[i] = {u = u, x = x, z = z, normal = def.speed, nilai = def.metalCost, artileri = artileri and artileri[id]}
            cx, cz, total = cx + x, cz + z, total + def.metalCost
        end
        cx, cz = cx / #titik, cz / #titik
        local tengahX, tengahZ, berat = 0, 0, 0     -- where the strength is
        for _, t in ipairs(titik) do
            if not t.artileri then tengahX, tengahZ, berat = tengahX + t.x * t.nilai, tengahZ + t.z * t.nilai, berat + t.nilai end
        end
        if berat > 0 then tengahX, tengahZ = tengahX / berat, tengahZ / berat else tengahX, tengahZ = cx, cz end
        local urut = {}
        for _, t in ipairs(titik) do if not t.artileri then urut[#urut + 1] = t end end
        if #urut == 0 then urut = {unpack(titik)} end
        table.sort(urut, function(a, b)
            if a.normal ~= b.normal then return a.normal < b.normal end
            return a.u < b.u
        end)
        local ketua, lewat = urut[1], 0
        for _, t in ipairs(urut) do
            ketua = t
            lewat = lewat + t.nilai
            if lewat > (1 - RAPAT) * total then break end
        end
        local lambat = ketua.normal
        local dx, dz = tx - cx, tz - cz
        local p = math.max(1, math.sqrt(dx * dx + dz * dz))
        dx, dz = dx / p, dz / p
        local depan, belakang
        for _, t in ipairs(titik) do
            t.maju = (t.x - tengahX) * dx + (t.z - tengahZ) * dz
            if not t.artileri then
                if not depan or t.maju > depan.maju then depan = t end
                if not belakang or t.maju < belakang.maju then belakang = t end
            end
        end
        depan, belakang = depan or titik[1], belakang or titik[1]
        local bahaya = bahayaDekat(depan.x, depan.z, dx, dz, .15 * math.max(120, kuat))
        for _, t in ipairs(titik) do
            local lama = laju[t.u]
            -- The further ahead of the others, the slower: from their pace down to 40 % of it, 70 m ahead.
            local batas = lambat * math.max(.4, 1 - math.max(0, math.floor((t.maju - 80) / 80)) * .1)
            if bahaya and t.maju > (lama and -48 or 48) and t.normal > batas + .1 then
                if not lama or lama.batas ~= batas then
                    sp.MoveCtrl.SetGroundMoveTypeData(t.u, {maxSpeed = batas, maxWantedSpeed = batas})
                    statistik.batas = statistik.batas + 1
                end
                laju[t.u] = {normal = t.normal, batas = batas, frame = frame}
            elseif lama then
                o.lepas(t.u)
            end
        end
        ketua = ketua.u
        if not bolehKumpul or #titik < 2 then
            kumpul[k] = nil
            return ketua
        end
        local catatan = kumpul[k] or {ulang = 0}
        catatan.lihat = frame
        kumpul[k] = catatan
        if catatan.sampai then
            local radius, tiba = math.max(250, 90 * math.sqrt(#titik))^2, 0
            for _, t in ipairs(titik) do
                if jarak2(t.x, t.z, catatan.x, catatan.z) <= radius then tiba = tiba + t.nilai end
            end
            if tiba < RAPAT * total and frame < catatan.sampai and panas(catatan.x, catatan.z) < kuat * .6 then
                return ketua, catatan.x, catatan.z
            end
            catatan.sampai, catatan.ulang = nil, frame + 22 * Game.gameSpeed
            statistik.lanjut = statistik.lanjut + 1
            return ketua
        end
        if not bahaya or jarak2(cx, cz, tx, tz) < 480^2 then return ketua end
        -- Not again at the same place: a stretch of the way has to lie in between, or 22 seconds.
        if frame < catatan.ulang and catatan.x and jarak2(depan.x, depan.z, catatan.x, catatan.z) < 640^2 then return ketua end
        -- Close up at the front-most one that is not under fire yet; whoever is further ahead comes back to it.
        local titikKumpul
        for _, t in ipairs(titik) do
            if not t.artileri and (not titikKumpul or t.maju > titikKumpul.maju) and panas(t.x, t.z) < kuat * .3 then titikKumpul = t end
        end
        if not titikKumpul then return ketua end
        local renggang = depan.maju - belakang.maju > math.max(420, 150 * math.sqrt(#titik))
        for _, t in ipairs(titik) do
            if not t.artileri and jarak2(t.x, t.z, cx, cz) > math.max(280, 100 * math.sqrt(#titik))^2 then renggang = true break end
        end
        if renggang then
            catatan.x, catatan.z = titikKumpul.x, titikKumpul.z
            -- as long as the slowest needs to come up, within reason
            catatan.sampai = frame + math.min(40, math.max(8, (depan.maju - belakang.maju) / math.max(8, lambat) + 4)) * Game.gameSpeed
            statistik.kumpul = statistik.kumpul + 1
            return ketua, catatan.x, catatan.z
        end
        return ketua
    end
