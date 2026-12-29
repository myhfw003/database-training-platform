-- 检查 SHOW REPLICA STATUS；若复制线程未运行则启动
START REPLICA;
-- 若数据已不一致，可在工作区“拓扑视图”点击“重建从库”
