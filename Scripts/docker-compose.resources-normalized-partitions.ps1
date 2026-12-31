<#
.SYNOPSIS
    Gives the local ResourcesNormalized topic two partitions, so that MeasureEval and MeasureEvalFirely can each
    read one. See dev-docs/measureeval-side-by-side.md.
.DESCRIPTION
    create-topics-rest.sh never changes a topic that exists, so a stack created before topics.txt changed keeps its
    old partitions. This script:
      1. stops if there are still messages to read;
      2. adds the missing partition, which deletes nothing. Kafka cannot remove a partition, so a topic with more
         than two has to be deleted and created again, and that happens only with -Recreate;
      3. sets both pinned consumer groups to the end of the topic. They are new, and would otherwise start by
         reading the messages that are already there, which are in the old schema.
    Stop the services that read or write the topic first.
.PARAMETER Container
    The Kafka container.
.PARAMETER SkipUnread
    Go on although messages are waiting to be read. They will never be evaluated.
.PARAMETER Recreate
    Allow deleting the topic, with every message in it, when it has more than two partitions.
#>
[CmdletBinding()]
param(
    [string]$Container = 'kafka-broker',
    [switch]$SkipUnread,
    [switch]$Recreate
)
$ErrorActionPreference = 'Stop'
$topic = 'ResourcesNormalized'
$partitions = 2
$common = '--bootstrap-server localhost:9092 --command-config /etc/kafka-client.properties'
# Partition => the group that reads it: PinnedPartitionContainerFactory (Java) and MeasureEvalFirely.
$groups = @{ 0 = "measureeval-events-$topic-0"; 1 = 'measureeval-firely' }

function Invoke-Kafka([string]$Command) {
    $output = docker exec $Container sh -c $Command 2>&1 | ForEach-Object { "$_" }
    if ($LASTEXITCODE -ne 0) { throw "Failed: $Command`n$($output -join "`n")" }
    $output
}
function Get-PartitionCount {
    $line = Invoke-Kafka "kafka-topics.sh $common --describe --topic $topic" | Select-String 'PartitionCount:\s*(\d+)'
    if (-not $line) { throw "Topic $topic was not found." }
    [int]$line.Matches[0].Groups[1].Value
}

# Each group's position on the topic: partition, messages left, and whether a running service reads it.
function Get-Position([string]$Group) {
    docker exec $Container sh -c "kafka-consumer-groups.sh $common --describe --group $Group" 2>&1 |
        ForEach-Object { "$_" } | Where-Object { $_ -match "^\S+\s+$topic\s+\d+\s" } | ForEach-Object {
            $columns = $_ -split '\s+'
            [pscustomobject]@{
                Group = $Group; Partition = $columns[2]
                Left = if ($columns[5] -match '^\d+$') { [long]$columns[5] } else { 0 }
                Active = $columns.Count -gt 6 -and $columns[6] -and $columns[6] -ne '-'
            }
        }
}
$positions = @($groups.Values | ForEach-Object { Get-Position $_ })
$shared = @(Get-Position 'measureeval-events')
# Once MeasureEval is pinned it no longer moves the shared group, whose position then says nothing.
if (-not ($positions | Where-Object Group -eq $groups[0])) { $positions += $shared }
foreach ($position in $positions + $shared) {
    if ($position.Active) { throw "$($position.Group) is still being read by a running service. Stop MeasureEval, MeasureEvalFirely and Normalization first." }
}
foreach ($position in $positions) {
    if ($position.Left -gt 0 -and -not $SkipUnread) {
        throw "$($position.Group) still has $($position.Left) messages to read on partition $($position.Partition). Let it finish first, or pass -SkipUnread to leave them unread."
    }
}

$current = Get-PartitionCount
if ($current -lt $partitions) {
    Invoke-Kafka "kafka-topics.sh $common --alter --topic $topic --partitions $partitions" | Out-Null
}
elseif ($current -gt $partitions) {
    if (-not $Recreate) {
        throw "$topic has $current partitions, and Kafka cannot remove one. Run again with -Recreate to delete the topic, with its messages, and create it again."
    }
    Invoke-Kafka "kafka-topics.sh $common --delete --topic $topic" | Out-Null
    # Deletion finishes in the background; creating fails until it has.
    for ($attempt = 1; ; $attempt++) {
        Start-Sleep -Seconds 1
        try { Invoke-Kafka "kafka-topics.sh $common --create --topic $topic --partitions $partitions --replication-factor 1" | Out-Null; break }
        catch { if ($attempt -ge 15) { throw } }
    }
}

foreach ($partition in $groups.Keys) {
    Invoke-Kafka "kafka-consumer-groups.sh $common --reset-offsets --to-latest --execute --topic ${topic}:$partition --group $($groups[$partition])" | Out-Null
}
$after = Get-PartitionCount
if ($after -ne $partitions) { throw "$topic has $after partitions instead of $partitions." }
"$topic had $current partition(s) and now has $after."
