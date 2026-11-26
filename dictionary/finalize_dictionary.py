import base64,json,re,sys
from pathlib import Path
r=Path(__file__).parent
d=json.loads((r/'machine-translations.json').read_text(encoding='utf-8'))
fixes={
 'Map backup':'关联已有备份',
 'Ready to Apply':'确认设置',
 'Volume Level Restore':'卷级恢复',
 'Volume level restore':'卷级恢复',
 'Restore volume':'恢复磁盘卷',
 'Restored volume':'已恢复的磁盘卷',
 'Extended volume':'扩展卷',
 'Checking volume {0}':'正在检查磁盘卷 {0}',
 'Volume: {0}':'磁盘卷：{0}',
 'Failed to extend volume {0}':'无法扩展磁盘卷 {0}',
 'Failed to restore volume':'无法恢复磁盘卷',
 'There are no volume modifications for {0}':'磁盘卷 {0} 没有变更',
 "Unable to get volume part from link '{0}'.":'无法从链接「{0}」获取磁盘卷的组成部分。',
 'Active full backup':'主动全量备份',
 'Active Full Backup and Retention Policy':'主动全量备份与保留策略',
 'Create active full backups periodically':'定期执行主动全量备份',
 'Create active full backups {0}':'执行主动全量备份 {0}',
 'Synthetic full backup':'合成全量备份',
 'Create synthetic full backups periodically':'定期创建合成全量备份',
 'If encryption is {0}, the next backup will be Active Full.{1}Proceed anyway?':'如果{0}加密，下次将执行主动全量备份。{1}仍要继续吗？',
 'Backup data is corrupted, perform an Active Full backup as soon as possible':'备份数据已损坏，请尽快执行主动全量备份。',
 'Backup Cache':'备份缓存',
 'Backup taken:':'备份时间：',
 'Choose a locally attached drive to back up to.':'选择用于存放备份的本地驱动器。',
 'Click Advanced to enable periodic full backups, configure encryption and other backup file settings':'点击「高级」可设置定期全量备份、加密和其他备份文件选项。',
 'Defragment and compact full backup file':'整理并压实全量备份文件',
 'Job Wizard':'备份任务向导',
 'Keep backups for:':'备份保留期限：',
 'days (excluding days with no backup)':'天（未备份的日期不计入）',
 'Retention policy:':'保留策略：',
 'Daily at':'每天的备份时间',
 'Once backup is taken, computer should':'备份完成后，电脑将',
 'Keep running':'保持开机',
 'Back up no more often than every':'备份最短间隔',
 'When backup target is connected':'备份目标连接时',
 'Resume missed backup: [{0}]':'错过备份时的处理方式：[{0}]',
 'Run job':'运行备份任务',
 'Run the job automatically':'自动运行备份任务',
 'Run the job when I click Finish':'点击「完成」后立即运行备份任务',
 'Specify the schedule settings to run your backup job regularly.':'设置备份计划，让任务按时运行。',
 'Backup Location':'备份位置',
 'Windows Recovery Environment':'Windows 恢复环境',
 'Specify bare metal recovery media options.':'设置整机恢复启动盘的选项。',
 'Select restore point to perform recovery from.':'选择要恢复到的时间点。',
 'Restores the entire computer backup. All data on existing volumes of this computer will be overwritten with the data from backup file.':'从整机备份恢复计算机。此计算机现有磁盘卷上的所有数据都将被备份中的数据覆盖。',
 'Restore Veeam Agent for Windows backup to the original or a new computer.':'将 Veeam Agent for Windows 备份恢复到原计算机或另一台计算机。',
 'Name':'名称','Name:':'名称：','Description':'说明','Description:':'说明：',
 'Backup Mode':'备份模式','Destination':'备份目标','Local Storage':'本地存储',
 'Schedule':'备份计划','Summary':'摘要','New Backup Job':'新建备份任务',
 'Last backup:':'上次备份：','Backup settings are not configured':'尚未配置备份',
 'Recovery media has not been created':'尚未创建恢复启动盘','Just now':'刚刚',
 'Next':'下一步','Next >':'下一步 >','&Next >':'下一步 >','< Previous':'< 上一步',
 '< &Previous':'< 上一步','Previous':'上一步','Back':'返回','Finish':'完成','&Finish':'完成',
 'OK':'确定','&OK':'确定','Yes':'是','No':'否','Cancel':'取消','&Cancel':'取消',
 'Apply':'应用','Close':'关闭','&Close':'关闭','Exit':'退出','Help':'帮助',
 'Settings':'设置','About':'关于','Browse...':'浏览…','&Browse...':'浏览…',
 'Manage networks':'管理网络','Manage registered storage devices':'管理已注册的存储设备',
 'Configure and test':'配置并测试',
 'Last backup: {0}':'上次备份：{0}',
 'Optimal (recommended)':'最优（推荐）','Optimal':'最优','Auto (recommended)':'自动（推荐）',
 'Use this option to keep the existing compression level.':'保留现有的压缩级别。',
 'Use SQL Server authentication':'使用 SQL Server 身份验证',
 '{0,-48} : DMIO ID {1}':'{0,-48}：DMIO 标识 {1}',
 'Disabling compression usually reduces performance due to the increased amount of data that must be transferred.':'不压缩会增加需要传输的数据量，通常会降低性能。',
 'Dedupe-friendly':'适合去重设备',
 'Recommended compression level for certain deduplicating storage appliances and external WAN accelerators.':'适用于某些去重存储设备和外部广域网加速器的推荐压缩级别。',
 'Provides for the best compression to performance ratio, lowest backup proxy CPU usage and fastest restore.':'在压缩率与性能之间取得最佳平衡，备份代理 CPU 占用最低，还原速度最快。',
 'Provides up to 60% additional data reduction over Optimal at the cost of 2x higher CPU usage and 2x slower restore.':'相比“最优”，数据体积最多可再减少 60%，但 CPU 占用和还原耗时约为其两倍。',
 'Extreme':'极限',
 'Provides up to 33% additional data reduction over High at the cost of 5x higher CPU usage.':'相比“高”，数据体积最多可再减少 33%，但 CPU 占用约为其五倍。',
 'Keeps the existing block size of source backup files.':'保留源备份文件现有的数据块大小。',
 '8MB (not recommended)':'8 MB（不推荐）','1MB (recommended)':'1 MB（推荐）',
 'Provided for compatibility with certain object storage. Increases the repository space consumption by a few times comparing to 1MB.':'用于兼容某些对象存储。相比 1 MB，备份存储空间占用会增加数倍。',
 'Required for processing machines with disks larger than 100TB. Reduces dedupe ratio and increases the size of incremental backups.':'备份磁盘大于 100 TB 的计算机时需要使用此设置。它会降低去重率，并增大增量备份的体积。',
 'Delivers the optimal combination of backup speed, granular restore performance and repository space consumption.':'在备份速度、局部还原性能和备份存储空间占用之间取得最佳平衡。',
 'Better dedupe ratio and smaller incremental backups at the cost of slightly reduced performance. Not recommended for object storage.':'去重率更高，增量备份更小，但性能略有降低。不建议用于对象存储。',
 'Best dedupe ratio and smallest incremental backups at the cost of reduced performance. Not recommended for object storage.':'去重率最高，增量备份最小，但性能有所降低。不建议用于对象存储。',
 'Details':'详细信息','Details...':'详细信息…','Backup Now':'立即备份','Backup now':'立即备份',
 'Add New Job...':'添加新任务…','Add new job...':'添加新任务…','_Add New Job...':'添加新任务…',
 'Configure backup':'配置备份','Entire computer':'整台计算机','&Entire computer':'整台计算机',
 '&Entire computer (recommended)':'整台计算机（推荐）',
 'Type in a name and description for this backup job.':'输入此备份任务的名称和说明。',
 'Bare Metal Recovery':'整机恢复','File Level Restore':'文件恢复','Create Recovery Media':'创建恢复启动盘',
 'Local storage':'本地存储','Shared folder':'共享文件夹','Backup cache':'备份缓存',
 'Recovery Media':'恢复启动盘','Backup':'备份','Restore':'还原','Free Edition':'免费版',
 'Everyday':'每天','On week-days':'工作日','On these days':'指定日期','Monday':'星期一','Tuesday':'星期二',
 'Wednesday':'星期三','Thursday':'星期四','Friday':'星期五','Saturday':'星期六','Sunday':'星期日',
 'First':'第一个','Second':'第二个','Third':'第三个','Fourth':'第四个','Last':'最后一个',
 'Days...':'日期…','&Days...':'日期…','Months...':'月份…','&Months...':'月份…',
 'day':'天','days':'天','hour':'小时','hours':'小时','minute':'分钟','minutes':'分钟',
 'week':'周','weeks':'周','month':'月','months':'月','year':'年','years':'年',
 '[To change the saved password, click here]':'[单击此处更改已保存的密码]',
 'File level &backup (slower)':'文件级备份（较慢）','&Volume level backup':'卷级备份',
 'Include external &USB drives':'包含外接 USB 硬盘',
 'Back up your entire computer image for fast recovery on any level. Deleted, temporary and page files are automatically excluded from the image to reduce the backup size.':'备份整台计算机的镜像，以便恢复整个系统、磁盘卷或单个文件。为减小备份体积，镜像会自动排除已删除的数据、临时文件和分页文件。',
 'Back up images of selected volumes, for example only data volumes. Deleted, temporary and page files are automatically excluded from the image to reduce the backup size.':'备份所选磁盘卷的镜像，例如仅备份数据盘。为减小备份体积，镜像会自动排除已删除的数据、临时文件和分页文件。',
 'Back up individual files and folders by mask. This mode produces an image-based backup with only selected files included in the image.':'按文件匹配规则备份指定文件和文件夹。此模式生成的备份镜像仅包含所选文件。',
 'This installation operates in free mode.\r\nWould you like to install a license file?':'当前安装以免费模式运行。\n是否安装许可证文件？',
 'Modern Standby power model detected. \r\n\r\nWith this power configuration, Veeam Agent for Windows cannot wake your computer from sleep to perform a backup. Please adjust your power settings accordingly.':'检测到现代待机（Modern Standby）电源模式。\n\n在此电源配置下，Veeam Agent for Windows 无法将计算机从睡眠状态唤醒以执行备份。请相应调整电源设置。',
 'Modern Standby power model detected.\r\n\r\nWith this power configuration, Veeam Agent for Windows cannot wake your computer from sleep to perform a backup. Please adjust your power settings accordingly.':'检测到现代待机（Modern Standby）电源模式。\n\n在此电源配置下，Veeam Agent for Windows 无法将计算机从睡眠状态唤醒以执行备份。请相应调整电源设置。',
 'Check Now':'立即检查',
 'Error':'错误',
 'Warning':'警告',
 'Automatically check and notify me on available updates':'自动检查更新并通知我',
 'Delete Cache':'删除缓存',
 'Revoke':'撤销',
 'Show sync history':'显示同步历史记录',
 'Submit Case':'提交工单',
 'Throttle backup activity when system is busy':'系统繁忙时限制备份速度',
 'Use secure connection (SSL/TLS)':'使用安全连接（SSL/TLS）',
 'Active Full':'主动全量备份',
 'General':'常规',
 'Throttling':'限速',
 'Throttling:':'限速：',
 'Network throttling':'网络限速',
 'Veeam Agent':'Veeam Agent',
 'Edit job':'编辑任务',
 'Remove job':'删除任务',
 'Remove job: {0}':'删除任务：{0}',
 'Removing the job...':'正在删除任务…',
 'Stop job':'停止任务',
 'Retry failed job':'重试失败的任务',
 'Job':'任务',
 'Job is completed':'任务已完成',
 'Job already started.':'任务已开始。',
 'Job started at':'任务开始于',
 'Job is not found':'找不到任务',
 'Schedule:':'备份计划：',
 'Schedule: {0}':'备份计划：{0}',
 'Schedule...':'计划…',
 'Enable the job when I click Finish':'点击「完成」后启用此任务',
 'Free edition does not support multiple jobs.':'免费版不支持多个备份任务。',
 'Unable to create new backup job: free edition does not support multiple jobs.':'无法创建新的备份任务：免费版不支持多个任务。',
 'Available bootable media types:':'可用的可启动介质类型：',
 'Recovery media image creation process will be aborted.{0}Exit anyway?':'恢复启动盘镜像创建过程将被中止。{0}仍要退出吗？',
 'Mounting Recovery Environment image':'正在挂载恢复环境镜像',
 'Opening a support case':'提交支持工单',
 'Submit a support case to Veeam Customer Support.':'向 Veeam 客户支持提交工单。',
 'We need a few more moments to open a support case for you.':'请稍候，正在为您准备支持工单。',
 'Failed to get active power scheme.':'无法获取当前电源方案。',
 'Agent is alive':'代理运行正常',
 'Agent is not alive':'代理未响应',
 'Cannot find agent personal certificate.':'找不到代理个人证书。'
}
d.update(fixes)
normalized={}
for en,zh in d.items():
    # Protect every .NET format placeholder exactly, including its formatting suffix.
    if sorted(re.findall(r'\{\d+[^{}]*\}',en))!=sorted(re.findall(r'\{\d+[^{}]*\}',zh)):
        raise ValueError('Placeholder mismatch: '+en)
    key=en.replace('\r\n','\n').replace('&','').replace('_','').strip()
    if not key:continue
    zh=re.sub(r'^_(?=[\u4e00-\u9fff])','',zh)
    zh=zh.replace('备份作业','备份任务').replace('此作业','此任务').replace('该作业','该任务').replace('作业','任务')
    zh=zh.replace('目的地','目标位置').replace('裸机恢复','整机恢复').replace('还原点','恢复点')
    zh=zh.replace('时间表','计划').replace('支持案例','支持工单')
    en_low=en.lower()
    if 'files' not in en_low:
        zh=zh.replace('恢复媒体','恢复启动盘')
    zh=zh.replace('启动媒体','启动介质').replace('可用媒体','可用介质').replace('可启动媒体','可启动介质')
    if 'throttl' in en_low:
        zh=zh.replace('节流','限速')
    if 'volume' in en_low:
        zh=zh.replace('音量','磁盘卷')
    if 'mount' in en_low:
        zh=zh.replace('安装点','挂载点').replace('正在安装恢复点','正在挂载恢复点')
    zh=zh.replace('司机姓名','驱动名称')
    if 'name' in en_low and not any(w in en_low for w in ('owner','trustee','real name','user')):
        zh=zh.replace('姓名：','名称：')
    zh=zh.replace('图像级','镜像级').replace('用于图像备份','用于镜像备份')
    # Navigation mnemonics are omitted to keep labels compact; original accelerators remain attached.
    zh=re.sub(r'\s*[（(]&[A-Za-z][）)]','',zh)
    if sorted(re.findall(r'\{\d+[^{}]*\}',en))!=sorted(re.findall(r'\{\d+[^{}]*\}',zh)):
        raise ValueError('Placeholder mismatch after normalization: '+en)
    normalized[key]=zh
for en,zh in fixes.items():normalized[en.replace('\r\n','\n').replace('&','').replace('_','').strip()]=zh
tsv_out=Path(sys.argv[1]) if len(sys.argv)>1 else r.parent/'build'/'translations.tsv'
tsv_out.parent.mkdir(parents=True,exist_ok=True)
tsv_out.write_text('\n'.join(base64.b64encode(k.encode()).decode()+'\t'+base64.b64encode(v.encode()).decode() for k,v in sorted(normalized.items())),encoding='utf-8')
(r/'reviewed-translations.json').write_text(json.dumps(normalized,ensure_ascii=False,indent=2),encoding='utf-8')
print('Offline dictionary entries:',len(normalized))
