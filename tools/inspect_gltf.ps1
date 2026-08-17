param(
    [Parameter(Mandatory = $true)]
    [string]$Path,
    [switch]$ListNodes,
    [switch]$ListMeshes,
    [switch]$ListChannels
)

$ErrorActionPreference = 'Stop'

function Read-UInt32([byte[]]$Data, [int]$Offset) {
    return [BitConverter]::ToUInt32($Data, $Offset)
}

function Get-Value($Object, [string]$Property, $Default = $null) {
    if ($null -ne $Object -and $Object.PSObject.Properties.Name -contains $Property) {
        return $Object.$Property
    }
    return $Default
}

function Get-Array($Object, [string]$Property) {
    $value = Get-Value $Object $Property
    if ($null -eq $value) { return @() }
    return @($value)
}

function Format-Name($Object, [string]$Fallback) {
    $name = Get-Value $Object 'name'
    if ($null -eq $name -or $name -eq '') { return $Fallback }
    return [string]$name
}

$resolved = (Resolve-Path -LiteralPath $Path).Path
$bytes = [IO.File]::ReadAllBytes($resolved)
if ($bytes.Length -lt 20 -or [Text.Encoding]::ASCII.GetString($bytes, 0, 4) -ne 'glTF') {
    throw "Not a binary glTF file: $resolved"
}

$version = Read-UInt32 $bytes 4
$declaredLength = Read-UInt32 $bytes 8
$offset = 12
$jsonText = $null
$binLength = 0
while ($offset + 8 -le $bytes.Length) {
    $chunkLength = Read-UInt32 $bytes $offset
    $chunkType = Read-UInt32 $bytes ($offset + 4)
    $chunkStart = $offset + 8
    if ($chunkStart + $chunkLength -gt $bytes.Length) { throw "Invalid chunk bounds in $resolved" }
    if ($chunkType -eq 0x4E4F534A) {
        $jsonText = [Text.Encoding]::UTF8.GetString($bytes, $chunkStart, $chunkLength).TrimEnd([char]0, [char]32)
    } elseif ($chunkType -eq 0x004E4942) {
        $binLength = $chunkLength
    }
    $offset = $chunkStart + $chunkLength
}
if ($null -eq $jsonText) { throw "No JSON chunk in $resolved" }
$gltf = $jsonText | ConvertFrom-Json

$accessors = @(Get-Array $gltf 'accessors')
$meshes = @(Get-Array $gltf 'meshes')
$nodes = @(Get-Array $gltf 'nodes')
$skins = @(Get-Array $gltf 'skins')
$animations = @(Get-Array $gltf 'animations')
$materials = @(Get-Array $gltf 'materials')
$textures = @(Get-Array $gltf 'textures')
$images = @(Get-Array $gltf 'images')

Write-Output "FILE: $resolved"
Write-Output "GLTF_VERSION: $version DECLARED_LENGTH: $declaredLength FILE_BYTES: $($bytes.Length) JSON_BYTES: $([Text.Encoding]::UTF8.GetByteCount($jsonText)) BIN_CHUNK_BYTES: $binLength"
$scenes = @(Get-Array $gltf 'scenes')
Write-Output "SCENES: $($scenes.Count) DEFAULT_SCENE: $(Get-Value $gltf 'scene' 'none')"
for ($sceneIndex = 0; $sceneIndex -lt $scenes.Count; $sceneIndex++) {
    $scene = $scenes[$sceneIndex]
    $roots = (@(Get-Array $scene 'nodes')) -join ', '
    Write-Output "  SCENE[$sceneIndex] $(Format-Name $scene "scene-$sceneIndex") ROOTS: [$roots]"
}

Write-Output "NODES: $($nodes.Count)"
for ($nodeIndex = 0; $nodeIndex -lt $nodes.Count; $nodeIndex++) {
    $node = $nodes[$nodeIndex]
    $mesh = Get-Value $node 'mesh' 'none'
    $skin = Get-Value $node 'skin' 'none'
    $children = (Get-Array $node 'children') -join ','
    $translation = if ($null -ne (Get-Value $node 'translation')) { (@($node.translation) -join ',') } else { 'default' }
    $rotation = if ($null -ne (Get-Value $node 'rotation')) { (@($node.rotation) -join ',') } else { 'default' }
    $scale = if ($null -ne (Get-Value $node 'scale')) { (@($node.scale) -join ',') } else { 'default' }
    $isNamedStructureNode = $name = Get-Value $node 'name' ''
    if ($ListNodes -or $mesh -ne 'none' -or $skin -ne 'none' -or $children -ne '' -and $name -match 'Root|Armature|Joint|root') {
        Write-Output "  NODE[$nodeIndex] $(Format-Name $node "node-$nodeIndex") mesh=$mesh skin=$skin children=[$children] t=[$translation] r=[$rotation] s=[$scale]"
    }
}

Write-Output "MESHES: $($meshes.Count)"
$totalPrimitives = 0
$totalVertices = 0
$totalIndices = 0
$morphPrimitiveCount = 0
$meshNames = [Collections.Generic.List[string]]::new()
for ($meshIndex = 0; $meshIndex -lt $meshes.Count; $meshIndex++) {
    $mesh = $meshes[$meshIndex]
    $primitives = @(Get-Array $mesh 'primitives')
    if ($meshNames.Count -lt 12) { $meshNames.Add((Format-Name $mesh "mesh-$meshIndex")) }
    $totalPrimitives += $primitives.Count
    if ($ListMeshes) { Write-Output "  MESH[$meshIndex] $(Format-Name $mesh "mesh-$meshIndex") PRIMITIVES: $($primitives.Count)" }
    for ($primitiveIndex = 0; $primitiveIndex -lt $primitives.Count; $primitiveIndex++) {
        $primitive = $primitives[$primitiveIndex]
        $attributes = @($primitive.attributes.PSObject.Properties | ForEach-Object { "$($_.Name)=$($_.Value)" }) -join ' '
        $indexAccessor = Get-Value $primitive 'indices' 'none'
        $vertexCount = 'unknown'
        if ($primitive.attributes.POSITION -ne $null -and $primitive.attributes.POSITION -lt $accessors.Count) {
            $vertexCount = $accessors[$primitive.attributes.POSITION].count
        }
        $indexCount = 'none'
        if ($indexAccessor -ne 'none' -and $indexAccessor -lt $accessors.Count) { $indexCount = $accessors[$indexAccessor].count }
        if ($vertexCount -is [int] -or $vertexCount -is [long] -or $vertexCount -is [double]) { $totalVertices += $vertexCount }
        if ($indexCount -is [int] -or $indexCount -is [long] -or $indexCount -is [double]) { $totalIndices += $indexCount }
        $targets = @(Get-Array $primitive 'targets')
        if ($targets.Count -gt 0) { $morphPrimitiveCount++ }
        if ($ListMeshes) { Write-Output "    PRIMITIVE[$primitiveIndex] mode=$(Get-Value $primitive 'mode' 4) material=$(Get-Value $primitive 'material' 'none') vertices=$vertexCount indices=$indexCount morph_targets=$($targets.Count) attributes=[$attributes]" }
        for ($targetIndex = 0; $targetIndex -lt $targets.Count; $targetIndex++) {
            $targetAttributes = @($targets[$targetIndex].PSObject.Properties | ForEach-Object { "$($_.Name)=$($_.Value)" }) -join ' '
            if ($ListMeshes) { Write-Output "      MORPH[$targetIndex] [$targetAttributes]" }
        }
    }
}
Write-Output "MESH_SUMMARY: primitives=$totalPrimitives vertices=$totalVertices indices=$totalIndices primitives_with_morph_targets=$morphPrimitiveCount names=[$($meshNames -join '; ')]"

Write-Output "MATERIALS: $($materials.Count) TEXTURES: $($textures.Count) IMAGES: $($images.Count)"
for ($materialIndex = 0; $materialIndex -lt $materials.Count; $materialIndex++) {
    $material = $materials[$materialIndex]
    $pbr = Get-Value $material 'pbrMetallicRoughness'
    $baseColorTexture = if ($null -ne $pbr) { Get-Value (Get-Value $pbr 'baseColorTexture') 'index' 'none' } else { 'none' }
    $normalTexture = Get-Value (Get-Value $material 'normalTexture') 'index' 'none'
    $occlusionTexture = Get-Value (Get-Value $material 'occlusionTexture') 'index' 'none'
    $emissiveTexture = Get-Value (Get-Value $material 'emissiveTexture') 'index' 'none'
    Write-Output "  MATERIAL[$materialIndex] $(Format-Name $material "material-$materialIndex") alpha=$(Get-Value $material 'alphaMode' 'OPAQUE') baseColorTexture=$baseColorTexture normalTexture=$normalTexture occlusionTexture=$occlusionTexture emissiveTexture=$emissiveTexture"
}
for ($textureIndex = 0; $textureIndex -lt $textures.Count; $textureIndex++) {
    $texture = $textures[$textureIndex]
    Write-Output "  TEXTURE[$textureIndex] source=$(Get-Value $texture 'source' 'none') sampler=$(Get-Value $texture 'sampler' 'none')"
}
for ($imageIndex = 0; $imageIndex -lt $images.Count; $imageIndex++) {
    $image = $images[$imageIndex]
    $uri = Get-Value $image 'uri' 'embedded-buffer-view'
    Write-Output "  IMAGE[$imageIndex] $(Format-Name $image "image-$imageIndex") uri=$uri mime=$(Get-Value $image 'mimeType' 'none') bufferView=$(Get-Value $image 'bufferView' 'none')"
}

Write-Output "SKINS: $($skins.Count)"
for ($skinIndex = 0; $skinIndex -lt $skins.Count; $skinIndex++) {
    $skin = $skins[$skinIndex]
    $joints = @(Get-Array $skin 'joints')
    $ibm = Get-Value $skin 'inverseBindMatrices' 'none'
    $skeleton = Get-Value $skin 'skeleton' 'none'
    $ibmCount = 'none'
    if ($ibm -ne 'none' -and $ibm -lt $accessors.Count) { $ibmCount = $accessors[$ibm].count }
    $jointNames = @($joints | ForEach-Object { if ($_ -lt $nodes.Count) { Format-Name $nodes[$_] "node-$_" } else { "node-$_" } })
    $jointPreview = if ($jointNames.Count -le 12) { $jointNames -join ', ' } else { (($jointNames | Select-Object -First 6) -join ', ') + ', ..., ' + (($jointNames | Select-Object -Last 6) -join ', ') }
    Write-Output "  SKIN[$skinIndex] $(Format-Name $skin "skin-$skinIndex") skeleton=$skeleton joints=$($joints.Count) joint_indices=[$($joints -join ',')] joint_names=[$jointPreview] inverse_bind_accessor=$ibm inverse_bind_count=$ibmCount"
}

Write-Output "ANIMATIONS: $($animations.Count)"
for ($animationIndex = 0; $animationIndex -lt $animations.Count; $animationIndex++) {
    $animation = $animations[$animationIndex]
    $samplers = @(Get-Array $animation 'samplers')
    $channels = @(Get-Array $animation 'channels')
    $minTime = [double]::PositiveInfinity
    $maxTime = [double]::NegativeInfinity
    for ($samplerIndex = 0; $samplerIndex -lt $samplers.Count; $samplerIndex++) {
        $input = $samplers[$samplerIndex].input
        if ($input -lt $accessors.Count) {
            $accessor = $accessors[$input]
            if ($null -ne $accessor.min -and $null -ne $accessor.max) {
                $minTime = [Math]::Min($minTime, [double]$accessor.min[0])
                $maxTime = [Math]::Max($maxTime, [double]$accessor.max[0])
            }
        }
    }
    $duration = if ([double]::IsInfinity($maxTime)) { 'unknown' } else { ('{0:0.###}' -f ($maxTime - $minTime)) }
    Write-Output "  ANIMATION[$animationIndex] $(Format-Name $animation "animation-$animationIndex") samplers=$($samplers.Count) channels=$($channels.Count) time_range=$(if ([double]::IsInfinity($maxTime)) {'unknown'} else {'{0:0.###}-{1:0.###}' -f $minTime,$maxTime}) duration=$duration"
    $pathCounts = @{}
    $targetNames = [Collections.Generic.List[string]]::new()
    for ($channelIndex = 0; $channelIndex -lt $channels.Count; $channelIndex++) {
        $channel = $channels[$channelIndex]
        $samplerIndex = $channel.sampler
        $sampler = $samplers[$samplerIndex]
        $target = $channel.target
        $inputAccessor = $accessors[$sampler.input]
        $outputAccessor = $accessors[$sampler.output]
        $path = Get-Value $target 'path' 'none'
        if (-not $pathCounts.ContainsKey($path)) { $pathCounts[$path] = 0 }
        $pathCounts[$path]++
        $targetNode = Get-Value $target 'node' 'none'
        if ($targetNode -ne 'none' -and $targetNode -lt $nodes.Count) { $targetNames.Add((Format-Name $nodes[$targetNode] "node-$targetNode")) }
        if ($ListChannels) { Write-Output "    CHANNEL[$channelIndex] sampler=$samplerIndex node=$targetNode target_name=$(if ($targetNode -ne 'none' -and $targetNode -lt $nodes.Count) { Format-Name $nodes[$targetNode] "node-$targetNode" } else { 'none' }) path=$path interpolation=$(Get-Value $sampler 'interpolation' 'LINEAR') input_count=$($inputAccessor.count) output_count=$($outputAccessor.count) output_type=$($outputAccessor.type)" }
    }
    $uniqueTargets = @($targetNames | Select-Object -Unique)
    $pathSummary = @($pathCounts.GetEnumerator() | Sort-Object Name | ForEach-Object { "$($_.Name)=$($_.Value)" }) -join ', '
    $targetPreview = if ($uniqueTargets.Count -le 12) { $uniqueTargets -join ', ' } else { (($uniqueTargets | Select-Object -First 6) -join ', ') + ', ..., ' + (($uniqueTargets | Select-Object -Last 6) -join ', ') }
    Write-Output "    CHANNEL_SUMMARY: paths=[$pathSummary] unique_target_nodes=$($uniqueTargets.Count) target_names=[$targetPreview]"
}

$animationExtensions = Get-Value $gltf 'extensions'
if ($null -ne $animationExtensions) { Write-Output "TOP_LEVEL_EXTENSIONS: $(@($animationExtensions.PSObject.Properties | ForEach-Object { $_.Name }) -join ', ')" }
